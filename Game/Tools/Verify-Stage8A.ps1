[CmdletBinding()]
param([ValidateSet('Debug','Release')][string]$Configuration = 'Release', [switch]$IncludeMySql)
$ErrorActionPreference = 'Stop'
$gameRoot = Split-Path -Parent $PSScriptRoot
$required = @('Tools/Verify-Build.ps1', 'Persistence/Operations/InspectInterruptedOwnership.sql', 'Persistence/Operations/RecoverInterruptedCheckpoint.sql', 'GameTest/Persistence.MySql.Tests/Game.Persistence.MySql.Tests.csproj', 'GameTest/OwnershipRecoveryTests/Game.OwnershipRecoveryTests.csproj')
foreach ($file in $required) {
    if (!(Test-Path -LiteralPath (Join-Path $gameRoot $file) -PathType Leaf)) { throw "Missing Stage 8A file: $file" }
}
Get-Command dotnet -ErrorAction Stop | Out-Null
$previousDb = [Environment]::GetEnvironmentVariable('CORE_DATA_TEST_DB', 'Process')
if ($IncludeMySql -and [string]::IsNullOrWhiteSpace($previousDb)) { throw 'IncludeMySql requires CORE_DATA_TEST_DB pointing to a new empty dedicated test database.' }
Push-Location $gameRoot
try {
    [Environment]::SetEnvironmentVariable('CORE_DATA_TEST_DB', $null, 'Process')
    & (Join-Path $PSScriptRoot 'Verify-Build.ps1') -Configuration $Configuration -IncludeViewerApp -IncludeCoreTests
    & dotnet build 'GameTest/Persistence.MySql.Tests/Game.Persistence.MySql.Tests.csproj' -c $Configuration -p:SkipXlsxGeneration=true -m:1
    if ($LASTEXITCODE -ne 0) { throw "MySQL test project build failed: $LASTEXITCODE" }
    & dotnet run --project 'GameTest/OwnershipRecoveryTests/Game.OwnershipRecoveryTests.csproj' -c $Configuration -p:SkipXlsxGeneration=true
    if ($LASTEXITCODE -ne 0) { throw "Ownership recovery regression failed: $LASTEXITCODE" }
    Write-Host 'Stage 8A offline build and regression checks passed.'
    if ($IncludeMySql) {
        [Environment]::SetEnvironmentVariable('CORE_DATA_TEST_DB', $previousDb, 'Process')
        & dotnet run --project 'GameTest/Persistence.MySql.Tests/Game.Persistence.MySql.Tests.csproj' -c $Configuration -p:SkipXlsxGeneration=true
        if ($LASTEXITCODE -ne 0) { throw "MySQL integration failed: $LASTEXITCODE" }
        Write-Host 'MySQL integration passed.'
    } else {
        Write-Host 'MySQL execution NOT tested (opt-in required).'
    }
    Write-Host 'Live ownership transfer and fault injection NOT tested.' 
}
finally {
    [Environment]::SetEnvironmentVariable('CORE_DATA_TEST_DB', $previousDb, 'Process')
    Pop-Location
}
