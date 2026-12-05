[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [switch]$IncludeViewerApp,
    [switch]$IncludeCoreTests
)
$ErrorActionPreference = 'Stop'
$gameRoot = Split-Path -Parent $PSScriptRoot
$root = Split-Path -Parent $gameRoot
function Invoke-Dotnet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed ($LASTEXITCODE): $($Arguments -join ' ')" }
}
$projects = @(
    'GameTest/AccountTests/Game.AccountTests.csproj',
    'GameTest/TravelTests/Game.TravelTests.csproj',
    'GameTest/MapCore.Tests/Game.MapCore.Tests.csproj',
    'GameTest/XlsxConverter.Test/XlsxConverter.Tests.csproj',
    'GameTest/GameViewer.Tests/GameViewer.Tests.csproj'
)
$required = @('Util/DurableOperationJournal.cs', 'Data/OperationLedger.cs', 'Tests/Core.Tests.csproj')
foreach ($file in $required) {
    if (!(Test-Path (Join-Path $root "Library/Core/$file"))) { throw "Required upgraded Core file missing: $file. Apply Core_stage2F_hotfix or compatible newer Core first." }
}
$worker = Get-Content (Join-Path $root 'Library/Core/Util/WriteBehindWorker.cs') -Raw
if ($worker -notmatch 'FlushKeyWithoutLoss' -or $worker -notmatch 'compareVersion') { throw 'Incompatible Core WriteBehindWorker.' }
# Never inherit a database integration test connection into this runner.
$previousDb = [Environment]::GetEnvironmentVariable('CORE_DATA_TEST_DB', 'Process')
Push-Location $gameRoot
try {
    [Environment]::SetEnvironmentVariable('CORE_DATA_TEST_DB', $null, 'Process')
    Invoke-Dotnet -Arguments @('build', 'Game.sln', '-c', $Configuration, '-p:SkipXlsxGeneration=true', '-m:1')
    foreach ($project in $projects) {
        Invoke-Dotnet -Arguments @('run', '--project', $project, '-c', $Configuration, '-p:SkipXlsxGeneration=true')
    }
    if ($IncludeCoreTests) {
        Invoke-Dotnet -Arguments @('test', '../Library/Core/Tests/Core.Tests.csproj', '-c', $Configuration, '-m:1')
    }
    if ($IncludeViewerApp) {
        Invoke-Dotnet -Arguments @('build', 'GameViewer/GameViewer.sln', '-c', $Configuration, '-m:1')
    }
    Write-Host 'Selected build and regression checks passed.'
}
finally {
    [Environment]::SetEnvironmentVariable('CORE_DATA_TEST_DB', $previousDb, 'Process')
    Pop-Location
}
