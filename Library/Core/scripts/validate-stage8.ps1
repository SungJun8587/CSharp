param([string]$MySqlConnectorVersion = '', [switch]$SkipMySql, [switch]$FormatCheck)
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$logDir = Join-Path (Get-Location) 'TestResults/stage8'
New-Item -ItemType Directory -Force $logDir | Out-Null
$props = @('-p:CoreIsolatedOutput=true')
if ($MySqlConnectorVersion) { $props += "-p:CoreMySqlConnectorVersion=$MySqlConnectorVersion" }
if ($SkipMySql) { $props += '-p:SkipMySql=true' }
$target = if ($SkipMySql) { 'Tests/Core.Tests.csproj' } else { 'Core.sln' }
function Invoke-Logged([string]$Name, [string[]]$Arguments) {
    & dotnet @Arguments 2>&1 | Tee-Object -FilePath (Join-Path $logDir "$Name.log")
    if ($LASTEXITCODE -ne 0) { throw "dotnet $Name failed ($LASTEXITCODE). See TestResults/stage8." }
}
Invoke-Logged 'environment' @('--info')
Invoke-Logged 'restore' (@('restore', $target) + $props)
foreach ($config in @('Debug', 'Release')) {
    Invoke-Logged "build-$config" (@('build', $target, '-c', $config, '--no-restore', "-bl:$logDir/build-$config.binlog") + $props)
    Invoke-Logged "test-$config" (@('test', 'Tests/Core.Tests.csproj', '-c', $config, '--no-build', '--no-restore', '--filter', 'Category!=Integration', '--logger', "trx;LogFileName=$config.trx", '--results-directory', $logDir) + $props)
}
if ($FormatCheck) {
    if ($SkipMySql -or $MySqlConnectorVersion) { throw 'FormatCheck requires the default full solution restore.' }
    Invoke-Logged 'format' @('format', 'whitespace', 'Core.sln', '--verify-no-changes', '--no-restore')
}
