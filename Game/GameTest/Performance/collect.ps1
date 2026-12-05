param(
    [Parameter(Mandatory=$true)][int[]]$ProcessIds,
    [Parameter(Mandatory=$true)][string]$Output,
    [ValidateRange(1,86400)][int]$Seconds=120
)
$ErrorActionPreference = 'Stop'
if (($ProcessIds | Sort-Object -Unique).Count -ne $ProcessIds.Count) { throw 'Duplicate process IDs' }
$previous = @{}
$identities = @{}
foreach ($id in $ProcessIds) {
    $p = Get-Process -Id $id
    $identities[$id] = $p.StartTime.ToUniversalTime().Ticks
}
$clock = [Diagnostics.Stopwatch]::StartNew()
$file = [IO.File]::Open($Output, [IO.FileMode]::CreateNew)
$writer = [IO.StreamWriter]::new($file)
try {
    $writer.WriteLine('utc,elapsed_ms,pid,name,cpu_core_percent,working_set_bytes,private_bytes,threads')
    do {
        foreach ($id in $ProcessIds) {
            $p = Get-Process -Id $id
            if ($p.StartTime.ToUniversalTime().Ticks -ne $identities[$id]) { throw "PID reused: $id" }
            $t = $clock.Elapsed.TotalSeconds
            $cpu = $p.TotalProcessorTime.TotalSeconds
            $rate = ''
            if ($previous.ContainsKey($id)) {
                $old = $previous[$id]
                $rate = (100 * ($cpu - $old.cpu) / ($t - $old.t)).ToString('F2',[Globalization.CultureInfo]::InvariantCulture)
            }
            $previous[$id] = @{cpu=$cpu;t=$t}
            $name = $p.ProcessName.Replace('"','""')
            $writer.WriteLine(('{0},{1},{2},"{3}",{4},{5},{6},{7}' -f [DateTime]::UtcNow.ToString('o'),$clock.ElapsedMilliseconds,$id,$name,$rate,$p.WorkingSet64,$p.PrivateMemorySize64,$p.Threads.Count))
        }
        $writer.Flush()
        if ($clock.Elapsed.TotalSeconds -ge $Seconds) { break }
        Start-Sleep -Milliseconds 1000
    } while ($true)
} finally { $writer.Dispose() }
