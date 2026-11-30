@echo off
setlocal enabledelayedexpansion
:: Check Administrator Privileges
net session >nul 2>&1
if %errorLevel% neq 0 (
    echo [ERROR] Must be run as Administrator!
    echo Right-click this script and select 'Run as administrator'.
    pause
    exit /b 1
)

set SERVICE_NAME=AppBlockerService
set WATCHDOG_EXE=
if exist "%~dp0AppBlocker.Watchdog\bin\Release\net9.0\AppBlocker.Watchdog.exe" set WATCHDOG_EXE=%~dp0AppBlocker.Watchdog\bin\Release\net9.0\AppBlocker.Watchdog.exe
if exist "%~dp0AppBlocker.Watchdog\bin\Debug\net9.0\AppBlocker.Watchdog.exe" set WATCHDOG_EXE=%~dp0AppBlocker.Watchdog\bin\Debug\net9.0\AppBlocker.Watchdog.exe
if exist "%~dp0Release_v2.0\Service\AppBlocker.Watchdog.exe" set WATCHDOG_EXE=%~dp0Release_v2.0\Service\AppBlocker.Watchdog.exe
if exist "%~dp0Release_v1.0\Service\AppBlocker.Watchdog.exe" set WATCHDOG_EXE=%~dp0Release_v1.0\Service\AppBlocker.Watchdog.exe

echo [1/4] Verifying Master PIN Authorization & Signaling Watchdog...
if defined WATCHDOG_EXE (
    "%WATCHDOG_EXE%" --has-pin >nul 2>&1
    if !errorLevel! equ 10 (
        echo Master PIN protection is active. Authorization is required to stop CrackerBlock.
        powershell -NoProfile -ExecutionPolicy Bypass -Command "$sec = Read-Host -AsSecureString 'Enter Master PIN (or Recovery Key CB-XXXX-XXXX-XXXX)'; $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($sec); try { $env:CRACKERBLOCK_AUTH_SECRET = [Runtime.InteropServices.Marshal]::PtrToStringAuto($bstr); $p = Start-Process -FilePath '%WATCHDOG_EXE%' -ArgumentList '--verify-auth' -Wait -PassThru -WindowStyle Hidden; exit $p.ExitCode } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr); $env:CRACKERBLOCK_AUTH_SECRET = $null }"
        if !errorLevel! neq 0 (
            echo.
            echo [DENIED] Invalid Master PIN or Recovery Key. Service stop aborted!
            pause
            exit /b 1
        )
    ) else (
        "%WATCHDOG_EXE%" --signal-shutdown >nul 2>&1
    )
)
taskkill /F /IM AppBlocker.Watchdog.exe >nul 2>&1

echo [2/4] Stopping %SERVICE_NAME% and waiting for clean exit...
sc.exe stop "%SERVICE_NAME%" >nul 2>&1
for /L %%i in (1,1,15) do (
    sc.exe query "%SERVICE_NAME%" 2>&1 | find /I "STOPPED" >nul && goto :service_stopped
    sc.exe query "%SERVICE_NAME%" 2>&1 | find /I "1060" >nul && goto :service_stopped
    timeout /t 1 /nobreak >nul
)
taskkill /F /IM AppBlocker.Service.exe >nul 2>&1
:service_stopped

:: Terminate any remaining UI instances
taskkill /F /IM AppBlocker.UI.exe >nul 2>&1

echo [3/4] Restoring Windows System Proxy Settings across all profiles...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$hives = @('HKCU:', 'HKLM:', 'Registry::HKEY_USERS\.DEFAULT', 'Registry::HKEY_USERS\S-1-5-18'); Get-ChildItem Registry::HKEY_USERS -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -like 'S-1-5-21-*' -and $_.PSChildName -notlike '*_Classes' } | ForEach-Object { $hives += $_.PSPath }; foreach ($h in $hives) { $p = Join-Path $h 'Software\Microsoft\Windows\CurrentVersion\Internet Settings'; if (Test-Path $p) { Set-ItemProperty -Path $p -Name ProxyEnable -Value 0 -Type DWord -ErrorAction SilentlyContinue; $srv = (Get-ItemProperty -Path $p -Name ProxyServer -ErrorAction SilentlyContinue).ProxyServer; if ($srv -and $srv -like '*18888*') { Remove-ItemProperty -Path $p -Name ProxyServer -ErrorAction SilentlyContinue } } }; $q = [char]34; Add-Type -TypeDefinition ('using System; using System.Runtime.InteropServices; public class WinInet { [DllImport(' + $q + 'wininet.dll' + $q + ')] public static extern bool InternetSetOption(IntPtr h, int o, IntPtr b, int l); }'); [WinInet]::InternetSetOption([IntPtr]::Zero, 39, [IntPtr]::Zero, 0) | Out-Null; [WinInet]::InternetSetOption([IntPtr]::Zero, 37, [IntPtr]::Zero, 0) | Out-Null" >nul 2>&1

echo [4/4] Flushing Windows DNS Cache...
ipconfig /flushdns >nul

echo.
echo ========================================================
echo  CrackerBlock Service stopped successfully!
echo  Windows System Proxy disabled and Internet restored.
echo ========================================================
pause
