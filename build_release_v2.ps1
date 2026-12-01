# CrackerBlock v2.0 — Automated Release Builder & Packager
param(
    [string]$OutputDir = "$PSScriptRoot\Release_v2.0",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"

Write-Host "========================================================" -ForegroundColor Cyan
Write-Host "     CrackerBlock v2.0 - Automated Release Packager     " -ForegroundColor Cyan
Write-Host "========================================================" -ForegroundColor Cyan

# Pre-flight check: Close Dashboard UI if open, and verify background service is stopped before wiping OutputDir
Stop-Process -Name "AppBlocker.UI" -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

$runningSvc = Get-Process -Name "AppBlocker.Service","AppBlocker.Watchdog" -ErrorAction SilentlyContinue
if ($runningSvc) {
    Write-Host ""
    Write-Host "[BLOCKED] CrackerBlock background service is currently running ($($runningSvc.Name -join ', '))." -ForegroundColor Yellow
    Write-Host "          Windows locks running EXE/DLL files inside $OutputDir." -ForegroundColor Yellow
    Write-Host "          Please run: D:\Locker\Release_v2.0\Uninstall_CrackerBlock.bat" -ForegroundColor Cyan
    Write-Host "          (Choose 'N' when asked to delete database/license so your data stays intact!)" -ForegroundColor Cyan
    Write-Host "          Then run build_release_v2.bat / build_release_v2.ps1 again." -ForegroundColor Cyan
    Write-Host ""
    exit 1
}

# 1. Clean output folder (preserve any local license_server.json inside Release_v2.0)
$PreservedLicenseCfg = $null
$ExistingReleaseCfg = Join-Path $OutputDir "license_server.json"
if (Test-Path $ExistingReleaseCfg) {
    $PreservedLicenseCfg = Get-Content -Path $ExistingReleaseCfg -Raw -Encoding UTF8
}

if (Test-Path $OutputDir) {
    Write-Host "[1/6] Cleaning existing $OutputDir..."
    Remove-Item -Path $OutputDir -Recurse -Force
}

$DashboardDir = Join-Path $OutputDir "Dashboard"
$ServiceDir   = Join-Path $OutputDir "Service"
$WatchdogTemp = Join-Path $env:TEMP ("cb_watchdog_pub_" + [Guid]::NewGuid().ToString("N"))
$LauncherTemp = Join-Path $env:TEMP ("cb_launcher_pub_" + [Guid]::NewGuid().ToString("N"))

New-Item -ItemType Directory -Path $DashboardDir -Force | Out-Null
New-Item -ItemType Directory -Path $ServiceDir   -Force | Out-Null

try {
    # 2. Publish CrackerBlock.Launcher (Single-File EXE)
    Write-Host "[2/6] Publishing CrackerBlock.Launcher -> CrackerBlock.exe..."
    dotnet publish "$PSScriptRoot\CrackerBlock.Launcher\CrackerBlock.Launcher.csproj" `
        -c Release -r $Runtime --self-contained false -p:PublishSingleFile=true -o $LauncherTemp --nologo
    Copy-Item -Path (Join-Path $LauncherTemp "CrackerBlock.exe") -Destination (Join-Path $OutputDir "CrackerBlock.exe") -Force

    # 3. Publish AppBlocker.UI -> Dashboard\
    Write-Host "[3/6] Publishing AppBlocker.UI -> Dashboard\..."
    dotnet publish "$PSScriptRoot\AppBlocker.UI\AppBlocker.UI.csproj" `
        -c Release -r $Runtime --self-contained false -o $DashboardDir --nologo

    # 4. Publish AppBlocker.Service -> Service\
    Write-Host "[4/6] Publishing AppBlocker.Service -> Service\..."
    dotnet publish "$PSScriptRoot\AppBlocker.Service\AppBlocker.Service.csproj" `
        -c Release -r $Runtime --self-contained false -o $ServiceDir --nologo

    # 5. Publish AppBlocker.Watchdog and bundle directly inside Service\
    Write-Host "[5/6] Publishing AppBlocker.Watchdog -> Service\..."
    dotnet publish "$PSScriptRoot\AppBlocker.Watchdog\AppBlocker.Watchdog.csproj" `
        -c Release -r $Runtime --self-contained false -o $WatchdogTemp --nologo

    Copy-Item -Path (Join-Path $WatchdogTemp "AppBlocker.Watchdog.*") -Destination $ServiceDir -Force

    # 6. Copy v2.0 Scripts & User Testing Manual
    Write-Host "[6/6] Copying Start/Uninstall scripts and documentation..."
    Copy-Item -Path "$PSScriptRoot\Release_v1.0\Start_CrackerBlock.bat" -Destination (Join-Path $OutputDir "Start_CrackerBlock.bat") -Force
    Copy-Item -Path "$PSScriptRoot\Release_v1.0\Uninstall_CrackerBlock.bat" -Destination (Join-Path $OutputDir "Uninstall_CrackerBlock.bat") -Force
    if (Test-Path "$PSScriptRoot\USER_TESTING_MANUAL.md") {
        Copy-Item -Path "$PSScriptRoot\USER_TESTING_MANUAL.md" -Destination (Join-Path $OutputDir "USER_TESTING_MANUAL.md") -Force
    }
    if (Test-Path "$PSScriptRoot\license_server.json") {
        Copy-Item -Path "$PSScriptRoot\license_server.json" -Destination (Join-Path $OutputDir "license_server.json") -Force
        Write-Host "      Bundled local license_server.json into $OutputDir" -ForegroundColor DarkCyan
    }
    elseif ($null -ne $PreservedLicenseCfg) {
        [System.IO.File]::WriteAllText((Join-Path $OutputDir "license_server.json"), $PreservedLicenseCfg, (New-Object System.Text.UTF8Encoding($false)))
        Write-Host "      Preserved existing license_server.json in $OutputDir" -ForegroundColor DarkCyan
    }

    Write-Host ""
    Write-Host "========================================================" -ForegroundColor Green
    Write-Host "  CrackerBlock v2.0 successfully packaged!" -ForegroundColor Green
    Write-Host "  Output: $OutputDir" -ForegroundColor Green
    Write-Host "========================================================" -ForegroundColor Green
}
finally {
    if (Test-Path $WatchdogTemp) { Remove-Item $WatchdogTemp -Recurse -Force -ErrorAction SilentlyContinue }
    if (Test-Path $LauncherTemp) { Remove-Item $LauncherTemp -Recurse -Force -ErrorAction SilentlyContinue }
}
