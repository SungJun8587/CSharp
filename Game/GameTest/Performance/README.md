# 7E-5 performance collection

Apply after 7E-4. From Game directory, on each Windows server, identify the actual Gateway/Zone process IDs with Get-Process. Run:

```powershell
powershell -File GameTest/Performance/collect.ps1 -ProcessIds 1234,5678 -Output server.csv -Seconds 180
```

When invoking from an existing PowerShell session use `& .\GameTest\Performance\collect.ps1 -ProcessIds 1234,5678 -Output server.csv -Seconds 180` (array binding). IDs are examples. CPU is percentage of one logical core (100% = one core); first sample is blank. Working set and private bytes are not interchangeable. Process exit/reuse aborts collection; partial CSV remains. Use separate filenames per host. Start collectors before admission; UTC is for manual correlation, not a synchronization guarantee.

```powershell
python GameTest/Performance/analyze.py worker1.csv worker2.csv --output report.json
```

The analyzer validates the exact 7E-4 schema, monotonic counters and per-zone sample times. Rates use cumulative counters divided by elapsed time since admission. It reports observed connectivity, not expected admission or test success. Totals are across independent windows, not concurrent throughput. No input or output is overwritten. Check worker exit codes separately. CPU CSV is separate, not automatically merged. Zone tick logs, authenticated load, database durability, clock synchronization and network utilization remain outside this patch. No production authentication changes.
