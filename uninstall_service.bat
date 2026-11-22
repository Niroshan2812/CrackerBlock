@echo off
net session >nul 2>&1
if %errorLevel% neq 0 (
    echo [ERROR] Must be run as Administrator!
    pause
    exit /b 1
)

set SERVICE_NAME=AppBlockerService

echo [1/7] Signaling Authorized Clean Shutdown & Terminating Watchdog/UI...
if exist "%~dp0AppBlocker.Watchdog\bin\Debug\net9.0\AppBlocker.Watchdog.exe" (
    "%~dp0AppBlocker.Watchdog\bin\Debug\net9.0\AppBlocker.Watchdog.exe" --signal-shutdown >nul 2>&1
)
if exist "%~dp0AppBlocker.Watchdog\bin\Release\net9.0\AppBlocker.Watchdog.exe" (
    "%~dp0AppBlocker.Watchdog\bin\Release\net9.0\AppBlocker.Watchdog.exe" --signal-shutdown >nul 2>&1
)
if exist "%~dp0Release_v1.0\Service\AppBlocker.Watchdog.exe" (
    "%~dp0Release_v1.0\Service\AppBlocker.Watchdog.exe" --signal-shutdown >nul 2>&1
)
taskkill /F /IM AppBlocker.Watchdog.exe >nul 2>&1
taskkill /F /IM AppBlocker.UI.exe >nul 2>&1

echo [2/7] Stopping %SERVICE_NAME% and waiting for full exit...
sc.exe stop "%SERVICE_NAME%" >nul 2>&1
for /L %%i in (1,1,15) do (
    sc.exe query "%SERVICE_NAME%" 2>&1 | find /I "STOPPED" >nul && goto :service_stopped
    sc.exe query "%SERVICE_NAME%" 2>&1 | find /I "1060" >nul && goto :service_stopped
    timeout /t 1 /nobreak >nul
)
taskkill /F /IM AppBlocker.Service.exe >nul 2>&1
timeout /t 1 /nobreak >nul
:service_stopped

echo [3/7] Deleting %SERVICE_NAME% Windows Service registration...
sc.exe delete "%SERVICE_NAME%" >nul 2>&1

echo [4/7] Restoring Windows System Proxy Settings across all profiles (HKCU, HKLM, SYSTEM, HKU)...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$hives = @('HKCU:', 'HKLM:', 'Registry::HKEY_USERS\.DEFAULT', 'Registry::HKEY_USERS\S-1-5-18'); Get-ChildItem Registry::HKEY_USERS -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -like 'S-1-5-21-*' -and $_.PSChildName -notlike '*_Classes' } | ForEach-Object { $hives += $_.PSPath }; foreach ($h in $hives) { $p = Join-Path $h 'Software\Microsoft\Windows\CurrentVersion\Internet Settings'; if (Test-Path $p) { Set-ItemProperty -Path $p -Name ProxyEnable -Value 0 -Type DWord -ErrorAction SilentlyContinue; $srv = (Get-ItemProperty -Path $p -Name ProxyServer -ErrorAction SilentlyContinue).ProxyServer; if ($srv -and $srv -like '*18888*') { Remove-ItemProperty -Path $p -Name ProxyServer -ErrorAction SilentlyContinue } } }; $q = [char]34; Add-Type -TypeDefinition ('using System; using System.Runtime.InteropServices; public class WinInet { [DllImport(' + $q + 'wininet.dll' + $q + ')] public static extern bool InternetSetOption(IntPtr h, int o, IntPtr b, int l); }'); [WinInet]::InternetSetOption([IntPtr]::Zero, 39, [IntPtr]::Zero, 0) | Out-Null; [WinInet]::InternetSetOption([IntPtr]::Zero, 37, [IntPtr]::Zero, 0) | Out-Null" >nul 2>&1

echo [5/7] Removing AppBlocker Root CA Certificate...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem Cert:\LocalMachine\Root, Cert:\CurrentUser\Root -ErrorAction SilentlyContinue | Where-Object { $_.Subject -like '*AppBlocker*' } | Remove-Item -Force -ErrorAction SilentlyContinue" >nul 2>&1

echo [6/7] Restoring Chrome/Edge/Brave/Firefox Policies, Startup Entries, Task Manager & Flushing DNS...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$hives = @('HKLM:', 'HKCU:'); Get-ChildItem Registry::HKEY_USERS -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -like 'S-1-5-21-*' -and $_.PSChildName -notlike '*_Classes' } | ForEach-Object { $hives += $_.PSPath }; foreach ($h in $hives) { foreach ($b in @('Software\Policies\Google\Chrome','Software\Policies\Microsoft\Edge','Software\Policies\BraveSoftware\Brave')) { $kp = Join-Path $h $b; if (Test-Path $kp) { foreach ($v in @('IncognitoModeAvailability','InPrivateModeAvailability','DnsOverHttpsMode','BuiltInDnsClientEnabled','ProxyMode')) { Remove-ItemProperty -Path $kp -Name $v -ErrorAction SilentlyContinue } } }; $ff = Join-Path $h 'Software\Policies\Mozilla\Firefox'; if (Test-Path $ff) { Remove-ItemProperty -Path $ff -Name DisablePrivateBrowsing -ErrorAction SilentlyContinue; foreach ($sub in @('DNSOverHTTPS','Proxy','Certificates')) { $sp = Join-Path $ff $sub; if (Test-Path $sp) { Remove-Item -Path $sp -Recurse -Force -ErrorAction SilentlyContinue } } }; $tm = Join-Path $h 'Software\Microsoft\Windows\CurrentVersion\Policies\System'; if (Test-Path $tm) { Remove-ItemProperty -Path $tm -Name DisableTaskMgr -ErrorAction SilentlyContinue }; $run = Join-Path $h 'Software\Microsoft\Windows\CurrentVersion\Run'; if (Test-Path $run) { Remove-ItemProperty -Path $run -Name CrackerBlockGuardian -ErrorAction SilentlyContinue }; $sa = Join-Path $h 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'; if (Test-Path $sa) { Remove-ItemProperty -Path $sa -Name CrackerBlockGuardian -ErrorAction SilentlyContinue } }" >nul 2>&1
ipconfig /flushdns >nul

echo [7/7] Purging AppBlocker Database & Master Credentials (%ProgramData%\AppBlocker)...
if exist "%ProgramData%\AppBlocker" (
    rmdir /S /Q "%ProgramData%\AppBlocker" >nul 2>&1
)

echo.
echo ========================================================
echo  AppBlocker Service uninstalled, database cleanly purged,
echo  and all OS/browser/startup settings restored!
echo ========================================================
pause
