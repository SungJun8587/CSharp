@echo off
setlocal EnableExtensions
cd /d "%~dp0"
echo [WARNING] Forced shutdown may lose unsaved game data.
echo This stops ALL instances of Game.AccountServer.exe,
echo Game.GatewayServer.exe and Game.ZoneServer.exe on this PC.
choice /C YN /N /M "Continue? [Y/N]: "
if errorlevel 2 exit /b 0
if not errorlevel 1 exit /b 1
powershell.exe -NoProfile -Command "$names=@('Game.GatewayServer','Game.ZoneServer','Game.AccountServer'); foreach($name in $names){ $items=@(Get-Process -Name $name -ErrorAction SilentlyContinue); if($items.Count -eq 0){ Write-Host ('[NOT RUNNING] '+$name); continue }; foreach($p in $items){ try { Stop-Process -InputObject $p -Force -ErrorAction Stop; Write-Host ('[STOP REQUESTED] '+$name+' PID='+$p.Id) } catch { Write-Warning ($name+' PID='+$p.Id+': '+$_.Exception.Message) } } }; Start-Sleep -Milliseconds 1000; $remaining=@(Get-Process -Name $names -ErrorAction SilentlyContinue); if($remaining.Count -gt 0){ $remaining | Format-Table ProcessName,Id; Write-Host '[FAILED] Server processes remain. Try running as administrator.'; exit 1 }; Write-Host '[OK] No matching server processes remain.'; exit 0"
set "RC=%ERRORLEVEL%"
pause
exit /b %RC%
