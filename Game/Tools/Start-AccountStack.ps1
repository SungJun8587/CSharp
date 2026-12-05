param([int[]]$Zones = (1..10), [ValidateSet('Release','Debug')][string]$Configuration = 'Release', [switch]$TrustDevelopmentCertificate)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$started = New-Object 'System.Collections.Generic.List[object]'
$settings = @{ Mode='ErrorOnly'; Directory='Logs/AccountStack'; ShowWarnings=$true; ShowServerOutput=$false; BufferLinesPerServer=500; RetentionDays=7 }
$configPath = Join-Path $PSScriptRoot 'AccountStack.json'
if (Test-Path -LiteralPath $configPath) {
    $cfg = Get-Content -LiteralPath $configPath -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($key in @($settings.Keys)) { if ($null -ne $cfg.Logging.$key) { $settings[$key] = $cfg.Logging.$key } }
}
if ($settings.Mode -notin @('None','ErrorOnly','All')) { throw 'Invalid logging mode.' }
if ([int]$settings.BufferLinesPerServer -lt 1 -or [int]$settings.BufferLinesPerServer -gt 10000) { throw 'BufferLinesPerServer must be 1..10000.' }
$baseLog = [string]$settings.Directory
if (-not [IO.Path]::IsPathRooted($baseLog)) { $baseLog = Join-Path $root $baseLog }
$logRoot = Join-Path $baseLog ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID)
$history = New-Object 'System.Collections.Generic.Queue[string]'
function Ensure-Log {
    if (-not (Test-Path -LiteralPath $logRoot)) {
        New-Item -ItemType Directory -Path $logRoot -Force | Out-Null
        New-Item -ItemType File -Path (Join-Path $logRoot '.accountstack-managed') -Force | Out-Null
    }
}
function Report([string]$message) {
    $line = "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss') $message"
    if ($settings.ShowWarnings -or -not $message.StartsWith('WARNING:')) { Write-Host $line }
    $history.Enqueue($line)
    while ($history.Count -gt 500) { $null = $history.Dequeue() }
    if ($settings.Mode -eq 'All') { Ensure-Log; Add-Content -LiteralPath (Join-Path $logRoot 'Launcher.log') -Value $line -Encoding UTF8 }
}
function Save-LauncherError {
    if ($settings.Mode -ne 'None') { Ensure-Log; $history.ToArray() | Set-Content -LiteralPath (Join-Path $logRoot 'Launcher.error.log') -Encoding UTF8 }
}
# Native callbacks run on CLR threads, without PowerShell runspace dependencies.
if (-not ('AccountStackCapture' -as [type])) { Add-Type -TypeDefinition @'
using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.RegularExpressions;
public sealed class AccountStackCapture {
    readonly object gate = new object();
    readonly Queue<string> history = new Queue<string>();
    readonly Queue<string> pending = new Queue<string>();
    readonly int limit;
    readonly bool stream;
    bool fault;
    static readonly Regex Error = new Regex(@"\b(error|fatal|critical|unhandled exception)\b|\bStart failed\b", RegexOptions.IgnoreCase);
    static readonly Regex Warning = new Regex(@"^\s*(warn(?:ing)?\b|\[warn(?:ing)?\])", RegexOptions.IgnoreCase);
    public AccountStackCapture(int limit, bool stream) { this.limit=limit; this.stream=stream; }
    public void Attach(Process p) { p.OutputDataReceived += (s,e) => Receive(e.Data,false); p.ErrorDataReceived += (s,e) => Receive(e.Data,true); }
    void Receive(string value, bool stderr) {
        if (value == null) return;
        bool error = !String.IsNullOrWhiteSpace(value) && !Warning.IsMatch(value) && (stderr || Error.IsMatch(value));
        string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + (stderr ? " [stderr] " : " [stdout] ") + value;
        lock(gate) {
            history.Enqueue(line); while(history.Count>limit) history.Dequeue();
            if(error && !fault) { fault=true; if(!stream) { foreach(string old in history) pending.Enqueue(old); } else pending.Enqueue(line); }
            else if(stream || fault) pending.Enqueue(line);
            // Bound memory even if the monitor is temporarily busy.
            while(pending.Count>Math.Max(10000,limit)) pending.Dequeue();
        }
    }
    public bool Fault { get { lock(gate) return fault; } }
    public string[] Snapshot() { lock(gate) return history.ToArray(); }
    public string[] Drain() { lock(gate) { string[] a=pending.ToArray(); pending.Clear(); return a; } }
}
'@
}
function Flush-Server($entry) {
    $lines = $entry.Capture.Drain()
    if ($settings.ShowServerOutput) { foreach ($line in $lines) { Write-Host "[$($entry.Name)] $line" } }
    if ($settings.Mode -eq 'None') { return }
    if ($settings.Mode -eq 'All' -or $entry.Capture.Fault) {
        if ($lines.Count -gt 0) { Ensure-Log; if ($settings.Mode -eq 'ErrorOnly' -and $settings.ShowServerOutput -and -not (Test-Path -LiteralPath $entry.Log)) { $lines = $entry.Capture.Snapshot() }; Add-Content -LiteralPath $entry.Log -Value $lines -Encoding UTF8 }
    }
}
function Initialize-HttpsCertificate {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK required to check the local HTTPS certificate.' }
    & dotnet dev-certs https --check --trust
    if ($LASTEXITCODE -eq 0) { return }
    if (-not $TrustDevelopmentCertificate) {
        throw 'HTTPS certificate not ready. Run dotnet dev-certs https --trust or rerun with -TrustDevelopmentCertificate.'
    }
    & dotnet dev-certs https --trust
    if ($LASTEXITCODE -ne 0) { throw 'HTTPS certificate setup failed.' }
    & dotnet dev-certs https --check --trust
    if ($LASTEXITCODE -ne 0) { throw 'HTTPS certificate check failed.' }
}
function Test-GameData($config) {
    $dir = [string]$config.GameDataDir
    if ([string]::IsNullOrWhiteSpace($dir)) { $dir = 'GameData' }
    if (-not [IO.Path]::IsPathRooted($dir)) { $dir = Join-Path $root $dir }
    foreach ($file in @('Hero.json','Monster.json','Spawn.json')) {
        if (-not (Test-Path -LiteralPath (Join-Path $dir $file) -PathType Leaf)) { throw "Missing game data: $dir/$file" }
    }
    $spawn = Read-Json (Join-Path $dir 'Spawn.json')
    foreach ($id in $Zones) {
        if (@($spawn.Spawn | Where-Object { $_.ZoneId -eq $id }).Count -eq 0) { Report "WARNING: Zone $id has no spawn rows in Spawn.json." }
    }
    if ($config.AdminCommands -eq $true) { Report 'WARNING: AdminCommands enabled; local development only.' }
}
function Resolve-Exe([string]$name) {
    $paths = @("Bin/$Configuration/Game.$name.exe", "$name/bin/$Configuration/Game.$name.exe")
    foreach ($path in $paths) { if (Test-Path $path -PathType Leaf) { return (Resolve-Path $path).Path } }
    throw "Missing $name executable ($Configuration). Build Game.sln first."
}
function Read-Json([string]$path) {
    if (-not [IO.Path]::IsPathRooted($path)) { $path = Join-Path $root $path }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing configuration: $path" }
    Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
}
function Write-Json([string]$path, $value) {
    if (-not [IO.Path]::IsPathRooted($path)) { $path = Join-Path $root $path }
    $path = [IO.Path]::GetFullPath($path)
    if (Test-Path -LiteralPath $path) {
        $existing = Read-Json $path
        if (($existing | ConvertTo-Json -Depth 50 -Compress) -ceq ($value | ConvertTo-Json -Depth 50 -Compress)) { return }
    }
    $temp = "$path.$([guid]::NewGuid().ToString('N')).tmp"
    $backup = "$temp.bak"
    try {
        [IO.File]::WriteAllText($temp, ($value | ConvertTo-Json -Depth 50), (New-Object System.Text.UTF8Encoding($false)))
        if ([IO.File]::Exists($path)) {
            [IO.File]::Replace($temp, $path, $backup)
            try { [IO.File]::Delete($backup) }
            catch { Write-Warning "Could not remove sensitive configuration backup: $backup" }
        }
        else { [IO.File]::Move($temp, $path) }
    } finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
}
function Set-Field($obj, [string]$name, $value) {
    $obj | Add-Member -MemberType NoteProperty -Name $name -Value $value -Force
}
function New-Secret {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes); [Convert]::ToBase64String($bytes) }
    finally { $rng.Dispose() }
}
function Blank($value) { [string]::IsNullOrWhiteSpace([string]$value) }
function Sync-File([string]$source, [string]$destination) {
    if ([IO.Path]::GetFullPath($source) -ine [IO.Path]::GetFullPath($destination)) {
        Copy-Item -LiteralPath $source -Destination $destination -Force
    }
}
function Start-Owned([string]$name, [string]$exe, [string]$arguments) {
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName=$exe; $info.Arguments=$arguments; $info.WorkingDirectory=$root
    $info.UseShellExecute=$false; $info.CreateNoWindow=$true
    $info.RedirectStandardOutput=$true; $info.RedirectStandardError=$true
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo=$info
    $capture = New-Object AccountStackCapture -ArgumentList ([int]$settings.BufferLinesPerServer), ([bool]($settings.Mode -eq 'All' -or $settings.ShowServerOutput))
    $capture.Attach($proc)
    if (-not $proc.Start()) { throw "Could not start $name" }
    $entry = [pscustomobject]@{ Name=$name; Process=$proc; Capture=$capture; Log=(Join-Path $logRoot "$name.$(if ($settings.Mode -eq 'All') {'log'} else {'error.log'})"); Reported=$false }
    $started.Add($entry)
    $proc.BeginOutputReadLine(); $proc.BeginErrorReadLine()
    Report "START $name PID=$($proc.Id)"
    return $entry
}
function Report-Exit($entry) {
    if ($entry.Reported) { return }
    $entry.Reported = $true
    $code = 'unavailable'
    try { $entry.Process.WaitForExit(); $code = [string]$entry.Process.ExitCode } catch {}
    Flush-Server $entry
    Report "EXIT $($entry.Name) PID=$($entry.Process.Id) code=$code"
    if ($code -ne '0' -and $settings.Mode -ne 'None') {
        Ensure-Log
        if (-not (Test-Path -LiteralPath $entry.Log)) { $entry.Capture.Snapshot() | Set-Content -LiteralPath $entry.Log -Encoding UTF8 }
        Add-Content -LiteralPath $entry.Log -Value "Process exit code: $code" -Encoding UTF8
        Save-LauncherError
    }
}
function Wait-Port([string]$hostName, [int]$port, $proc) {
    for ($i=0; $i -lt 60; $i++) {
        if ($proc.Process.HasExited) { Report-Exit $proc; throw "Startup failed: $($proc.Name). See $logRoot (if logging enabled)" }
        foreach ($entry in $started) { Flush-Server $entry }
        $tcp = New-Object System.Net.Sockets.TcpClient
        try { $task = $tcp.ConnectAsync($hostName,$port); if ($task.Wait(500) -and $tcp.Connected) { return } } catch {} finally { $tcp.Dispose() }
        Start-Sleep -Milliseconds 500
    }
    throw "Port not ready: ${hostName}:$port"
}
try {
    if ([int]$settings.RetentionDays -gt 0 -and (Test-Path -LiteralPath $baseLog)) {
        Get-ChildItem -LiteralPath $baseLog -Directory | Where-Object { $_.Name -match '^\d{8}-\d{6}-\d+$' -and $_.LastWriteTime -lt (Get-Date).AddDays(-[int]$settings.RetentionDays) -and (Test-Path -LiteralPath (Join-Path $_.FullName '.accountstack-managed')) } | ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction Continue }
    }
    $a = Resolve-Exe AccountServer; $g = Resolve-Exe GatewayServer; $z = Resolve-Exe ZoneServer
    $gc = Read-Json 'Config/gatewayserver_account_config.json'
    $zc = Read-Json 'Config/zoneserver_config.json'
    Test-GameData $zc
    if ($gc.RequireAccountAuth -ne $true) { throw 'RequireAccountAuth must be true.' }
    if (@($Zones | Sort-Object -Unique).Count -ne $Zones.Count -or @($Zones | Where-Object { $_ -lt 0 }).Count) { throw 'Invalid or duplicate zone IDs.' }
    $acPath = Join-Path $root 'AccountServer/appsettings.json'
    $featurePath = Join-Path $root 'GatewayServer/GatewayServer.Features.json'
    $featureOut = Join-Path (Split-Path -Parent $g) 'GatewayServer.Features.json'
    if (Test-Path -LiteralPath $acPath) { $ac = Read-Json $acPath }
    else { $ac = Read-Json 'AccountServer/appsettings.example.json' }
    if (Test-Path -LiteralPath $featurePath) { $features = Read-Json $featurePath }
    else { $features = Read-Json $featureOut }
    if ($null -eq $ac.Account -or $null -eq $features.Account) { throw 'Missing Account JSON section.' }
    if (Blank $ac.Account.GameDB) {
        if (Blank $gc.GameDB) { throw 'Set GameDB in Config/gatewayserver_account_config.json to your real MySQL connection string.' }
        Set-Field $ac.Account GameDB ([string]$gc.GameDB)
    }
    if (Blank $gc.GameDB) { throw 'Gateway GameDB is empty. Configure the same MySQL database in gatewayserver_account_config.json.' }
    if ($ac.Account.GameDB -cne $gc.GameDB) { throw 'Account and Gateway GameDB strings differ. Verify and align them manually.' }
    # Recover an existing deployed key if the source still contains an empty template.
    if (Test-Path -LiteralPath $featureOut) {
        $deployed = Read-Json $featureOut
        if (Blank $features.Account.GatewayKey) { Set-Field $features.Account GatewayKey $deployed.Account.GatewayKey }
        elseif (-not (Blank $deployed.Account.GatewayKey) -and $features.Account.GatewayKey -cne $deployed.Account.GatewayKey) { throw 'Source and deployed GatewayKey differ. Resolve manually before starting.' }
    }
    if (Blank $ac.Account.GatewayKey) {
        if (Blank $features.Account.GatewayKey) { Set-Field $ac.Account GatewayKey (New-Secret) }
        else { Set-Field $ac.Account GatewayKey $features.Account.GatewayKey }
    }
    if (Blank $ac.Account.AuthSecret) { Set-Field $ac.Account AuthSecret (New-Secret) }
    if (Blank $features.Account.GatewayKey) { Set-Field $features.Account GatewayKey $ac.Account.GatewayKey }
    if ($ac.Account.AuthSecret.Length -lt 32 -or $ac.Account.GatewayKey.Length -lt 32 -or $ac.Account.AuthSecret -ceq $ac.Account.GatewayKey) { throw 'Existing Account secrets must be distinct and at least 32 characters. Correct them manually.' }
    if ($features.Account.GatewayKey -cne $ac.Account.GatewayKey) { throw 'GatewayKey mismatch. Resolve manually; existing keys were not overwritten.' }
    if (Blank $ac.Urls) { Set-Field $ac Urls 'https://localhost:7443' }
    if (Blank $features.Account.Endpoint) { Set-Field $features.Account Endpoint $ac.Urls }
    $uri = [uri]$features.Account.Endpoint
    if (-not $uri.IsAbsoluteUri -or $uri.Scheme -ne 'https' -or -not $uri.IsLoopback) { throw 'Configure a local HTTPS Account.Endpoint.' }
    if ($ac.Urls -ne $features.Account.Endpoint) { throw 'Account Urls and Gateway Endpoint must match for this local launcher.' }
    if ($features.Account.TicketOnly -or $ac.Account.TicketOnly) { throw 'This launcher uses remote login, not ticket-only mode.' }
    if (-not $ac.Kestrel) { Initialize-HttpsCertificate }
    else { Report "Custom Kestrel configuration present; certificate validation left to Kestrel." }
    $hostName = [string]$gc.ZoneIP
    if ($hostName -eq '0.0.0.0' -or -not $hostName) { $hostName = '127.0.0.1' }
    $port = 7100; if ($gc.ZonePort) { $port = [int]$gc.ZonePort }
    foreach ($endpoint in @(@{HostName=$uri.Host;Port=$uri.Port}, @{HostName=$hostName;Port=$port})) {
        $tcp = New-Object System.Net.Sockets.TcpClient
        $connected = $false
        try { $task = $tcp.ConnectAsync($endpoint.HostName, [int]$endpoint.Port); $connected = $task.Wait(500) -and $tcp.Connected } catch {} finally { $tcp.Dispose() }
        if ($connected) { throw "Port already in use: $($endpoint.HostName):$($endpoint.Port). Stop existing stack before launching again." }
    }
    Write-Json $acPath $ac
    Write-Json $featurePath $features
    Sync-File $featurePath $featureOut
    Sync-File $acPath (Join-Path (Split-Path -Parent $a) 'appsettings.json')
    Write-Host 'Account configuration ready. Existing secrets preserved.'
    $ap = Start-Owned AccountServer $a ('--contentRoot "' + (Join-Path $root 'AccountServer') + '"')
    Wait-Port $uri.Host $uri.Port $ap
    $gp = Start-Owned GatewayServer $g '--config "Config\gatewayserver_account_config.json"'
    Wait-Port $hostName $port $gp
    foreach ($id in $Zones) { $null = Start-Owned "ZoneServer_$id" $z ('--config "Config\zoneserver_config.json" --zone-id {0} --name Zone{0}' -f $id) }
    Report 'Processes launched. TCP readiness does not guarantee zone registration.'
    Report 'Keep this console open to collect server output. Press F to request forced cleanup.'
    while ($true) {
        $alive = 0
        foreach ($entry in $started) {
            if ($entry.Process.HasExited) { Report-Exit $entry }
            else { Flush-Server $entry; $alive++ }
        }
        if ($alive -eq 0) { Report 'All server processes exited.'; break }
        if (-not [Console]::IsInputRedirected -and [Console]::KeyAvailable) {
            $key = [Console]::ReadKey($true).Key
            if ($key -eq 'Q') { Report "Detach disabled while output pipes are active." }
            if ($key -eq 'F') {
                $confirm = Read-Host 'Forced stop may lose pending saves. Type STOP to confirm'
                if ($confirm -ceq 'STOP') {
                    for ($i=$started.Count-1; $i -ge 0; $i--) {
                        $entry = $started[$i]
                        if (-not $entry.Process.HasExited) {
                            Report "FORCE STOP $($entry.Name) PID=$($entry.Process.Id)"
                            Stop-Process -InputObject $entry.Process -Force
                        }
                    }
                    break
                }
            }
        }
        Start-Sleep -Milliseconds 300
    }
} catch {
    Report "Launcher failed: $($_.Exception.Message)"
    Save-LauncherError
    foreach ($entry in $started) { Flush-Server $entry }
    # Keep readers alive after partial startup failure until the remaining servers exit.
    while (@($started | Where-Object { -not $_.Process.HasExited }).Count -gt 0) {
        foreach ($entry in $started) { if ($entry.Process.HasExited) { Report-Exit $entry } else { Flush-Server $entry } }
        if (-not [Console]::IsInputRedirected -and [Console]::KeyAvailable -and [Console]::ReadKey($true).Key -eq 'F') {
            if ((Read-Host 'Forced stop may lose pending saves. Type STOP to confirm') -ceq 'STOP') { foreach ($entry in $started) { if (-not $entry.Process.HasExited) { Stop-Process -InputObject $entry.Process -Force } } }
        }
        Start-Sleep -Milliseconds 300
    }
    throw
} finally {
    foreach ($entry in $started) {
        if (-not $entry.Process.HasExited) { Report "LEFT RUNNING $($entry.Name) PID=$($entry.Process.Id)" }
        if ($entry.Process.HasExited) { Report-Exit $entry }
        $entry.Process.Dispose()
    }
}
