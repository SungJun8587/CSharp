param([switch]$Integration, [switch]$Benchmarks)
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
function Invoke-Checked([string]$Command, [string[]]$Arguments) {
    & $Command @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Command failed: $LASTEXITCODE" }
}
Invoke-Checked dotnet @('--info')
Invoke-Checked dotnet @('restore', 'Core.sln')
foreach ($configuration in @('Debug', 'Release')) {
    Invoke-Checked dotnet @('build', 'Core.sln', '-c', $configuration, '-p:CoreIsolatedOutput=true', '--no-restore')
    Invoke-Checked dotnet @('test', 'Tests/Core.Tests.csproj', '-c', $configuration, '-p:CoreIsolatedOutput=true', '--no-build', '--filter', 'Category!=Integration', '--logger', 'trx', '--results-directory', "TestResults/$configuration")
}
if ($Integration) {
    try {
        Invoke-Checked docker @('compose', '-f', 'compose.test.yml', 'up', '-d', '--wait')
        $env:CORE_TEST_REDIS_HOST = '127.0.0.1'
        $env:CORE_TEST_REDIS_PORT = '16379'
        $env:CORE_DATA_TEST_DB = 'Server=127.0.0.1;Port=13306;Database=core_test;User ID=core_test;Password=local-test-password;SslMode=None'
        Invoke-Checked dotnet @('test', 'Tests/Core.Tests.csproj', '-c', 'Release', '-p:CoreIsolatedOutput=true', '--filter', 'Category=Integration')
        Invoke-Checked dotnet @('run', '--project', 'Demo/DataDemo/Core.DataDemo.csproj', '-c', 'Release', '-p:CoreIsolatedOutput=true')
        Invoke-Checked dotnet @('run', '--project', 'Demo/NetDemo/Core.NetDemo.csproj', '-c', 'Release', '-p:CoreIsolatedOutput=true')
    } finally { Invoke-Checked docker @('compose', '-f', 'compose.test.yml', 'down') }
}
if ($Benchmarks) { Invoke-Checked dotnet @('run', '--project', 'Benchmarks/Core.Benchmarks.csproj', '-c', 'Release', '-p:CoreIsolatedOutput=true', '--', '--filter', '*') }
