# CrackerBlock v2.0 — Automated Release Builder & Hybrid Installer Packager
param(
    [ValidateSet("Online", "Offline", "Both")]
    [string]$Mode = "Online",
    [string]$AppVersion = "2.0.0",
    [string]$OutputDir = "$PSScriptRoot\Release_v2.0",
    [string]$OfflineOutputDir = "$PSScriptRoot\Release_v2.0_Offline",
    [string]$InstallerOutputDir = "$PSScriptRoot\Release_v2.0_Installers",
    [string]$Runtime = "win-x64",
    [switch]$BuildInstaller
)

$ErrorActionPreference = "Stop"

Write-Host "========================================================" -ForegroundColor Cyan
Write-Host "  CrackerBlock v$AppVersion - Hybrid Release & Setup Packager" -ForegroundColor Cyan
Write-Host "  Mode: $Mode | BuildInstaller: $BuildInstaller" -ForegroundColor Cyan
Write-Host "========================================================" -ForegroundColor Cyan

# Pre-flight check: Close Dashboard UI if open, and verify background service is stopped before wiping OutputDir
Stop-Process -Name "AppBlocker.UI" -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

$runningSvc = Get-Process -Name "AppBlocker.Service","AppBlocker.Watchdog" -ErrorAction SilentlyContinue
if ($runningSvc) {
    Write-Host ""
    Write-Host "[BLOCKED] CrackerBlock background service is currently running ($($runningSvc.Name -join ', '))." -ForegroundColor Yellow
    Write-Host "          Windows locks running EXE/DLL files inside release directories." -ForegroundColor Yellow
    Write-Host "          Please uninstall/stop the service first (keep data = N) and run again." -ForegroundColor Cyan
    Write-Host ""
    exit 1
}

function Find-InnoSetupCompiler {
    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    $cmd = Get-Command "ISCC.exe" -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

function Publish-CrackerBlockPayload {
    param(
        [string]$TargetDir,
        [bool]$SelfContained,
        [string]$EditionLabel
    )

    Write-Host ""
    Write-Host "--- Building [$EditionLabel] Payload (SelfContained=$SelfContained) ---" -ForegroundColor Cyan

    # Preserve existing license_server.json if present in TargetDir or root/Release_v2.0
    $PreservedLicenseCfg = $null
    foreach ($cfgPath in @(
        (Join-Path $PSScriptRoot "license_server.json"),
        (Join-Path $TargetDir "license_server.json"),
        (Join-Path $OutputDir "license_server.json")
    )) {
        if (Test-Path $cfgPath) {
            $PreservedLicenseCfg = Get-Content -Path $cfgPath -Raw -Encoding UTF8
            break
        }
    }

    if (Test-Path $TargetDir) {
        Write-Host "[1/6] Cleaning existing $TargetDir..."
        Remove-Item -Path $TargetDir -Recurse -Force
    }

    $DashboardDir = Join-Path $TargetDir "Dashboard"
    $ServiceDir   = Join-Path $TargetDir "Service"
    $WatchdogTemp = Join-Path $env:TEMP ("cb_watchdog_pub_" + [Guid]::NewGuid().ToString("N"))
    $LauncherTemp = Join-Path $env:TEMP ("cb_launcher_pub_" + [Guid]::NewGuid().ToString("N"))

    New-Item -ItemType Directory -Path $DashboardDir -Force | Out-Null
    New-Item -ItemType Directory -Path $ServiceDir   -Force | Out-Null

    $scFlag = if ($SelfContained) { "true" } else { "false" }

    try {
        # 2. Publish CrackerBlock.Launcher -> CrackerBlock.exe
        Write-Host "[2/6] Publishing CrackerBlock.Launcher ($EditionLabel) -> CrackerBlock.exe..."
        dotnet publish "$PSScriptRoot\CrackerBlock.Launcher\CrackerBlock.Launcher.csproj" `
            -c Release -r $Runtime --self-contained $scFlag -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $LauncherTemp --nologo
        if ($LASTEXITCODE -ne 0) { throw "Launcher publish failed." }
        Copy-Item -Path (Join-Path $LauncherTemp "CrackerBlock.exe") -Destination (Join-Path $TargetDir "CrackerBlock.exe") -Force

        # 3. Publish AppBlocker.UI -> Dashboard\
        Write-Host "[3/6] Publishing AppBlocker.UI ($EditionLabel) -> Dashboard\..."
        dotnet publish "$PSScriptRoot\AppBlocker.UI\AppBlocker.UI.csproj" `
            -c Release -r $Runtime --self-contained $scFlag -o $DashboardDir --nologo
        if ($LASTEXITCODE -ne 0) { throw "UI publish failed." }

        # 4. Publish AppBlocker.Service -> Service\
        Write-Host "[4/6] Publishing AppBlocker.Service ($EditionLabel) -> Service\..."
        dotnet publish "$PSScriptRoot\AppBlocker.Service\AppBlocker.Service.csproj" `
            -c Release -r $Runtime --self-contained $scFlag -o $ServiceDir --nologo
        if ($LASTEXITCODE -ne 0) { throw "Service publish failed." }

        # 5. Publish AppBlocker.Watchdog and bundle directly inside Service\ (sharing runtime DLLs)
        Write-Host "[5/6] Publishing AppBlocker.Watchdog ($EditionLabel) -> Service\..."
        dotnet publish "$PSScriptRoot\AppBlocker.Watchdog\AppBlocker.Watchdog.csproj" `
            -c Release -r $Runtime --self-contained $scFlag -o $WatchdogTemp --nologo
        if ($LASTEXITCODE -ne 0) { throw "Watchdog publish failed." }

        Copy-Item -Path (Join-Path $WatchdogTemp "AppBlocker.Watchdog.*") -Destination $ServiceDir -Force

        # 6. Copy Scripts, Manual & License Server Config
        Write-Host "[6/6] Copying Start/Uninstall scripts and configuration..."
        Copy-Item -Path "$PSScriptRoot\Release_v1.0\Start_CrackerBlock.bat" -Destination (Join-Path $TargetDir "Start_CrackerBlock.bat") -Force
        Copy-Item -Path "$PSScriptRoot\Release_v1.0\Uninstall_CrackerBlock.bat" -Destination (Join-Path $TargetDir "Uninstall_CrackerBlock.bat") -Force
        if (Test-Path "$PSScriptRoot\USER_TESTING_MANUAL.md") {
            Copy-Item -Path "$PSScriptRoot\USER_TESTING_MANUAL.md" -Destination (Join-Path $TargetDir "USER_TESTING_MANUAL.md") -Force
        }
        if ($null -ne $PreservedLicenseCfg) {
            [System.IO.File]::WriteAllText((Join-Path $TargetDir "license_server.json"), $PreservedLicenseCfg, (New-Object System.Text.UTF8Encoding($false)))
            Write-Host "      Bundled license_server.json into $TargetDir" -ForegroundColor DarkCyan
        }
    }
    finally {
        if (Test-Path $WatchdogTemp) { Remove-Item $WatchdogTemp -Recurse -Force -ErrorAction SilentlyContinue }
        if (Test-Path $LauncherTemp) { Remove-Item $LauncherTemp -Recurse -Force -ErrorAction SilentlyContinue }
    }
}

$modesToBuild = if ($Mode -eq "Both") { @("Online", "Offline") } else { @($Mode) }
$builtTargets = @{}

foreach ($m in $modesToBuild) {
    if ($m -eq "Online") {
        Publish-CrackerBlockPayload -TargetDir $OutputDir -SelfContained $false -EditionLabel "Online"
        $builtTargets["Online"] = $OutputDir
    }
    else {
        Publish-CrackerBlockPayload -TargetDir $OfflineOutputDir -SelfContained $true -EditionLabel "Offline"
        $builtTargets["Offline"] = $OfflineOutputDir
    }
}

if ($BuildInstaller) {
    Write-Host ""
    Write-Host "========================================================" -ForegroundColor Cyan
    Write-Host "  Compiling Branded Inno Setup 6 Windows Installer(s)   " -ForegroundColor Cyan
    Write-Host "========================================================" -ForegroundColor Cyan

    $iscc = Find-InnoSetupCompiler
    if (-not $iscc) {
        Write-Host "[WARNING] Inno Setup 6 (ISCC.exe) was not found on this PC." -ForegroundColor Yellow
        Write-Host "          Install it via: winget install JRSoftware.InnoSetup" -ForegroundColor Cyan
        Write-Host "          Then re-run: .\build_release_v2.ps1 -Mode $Mode -BuildInstaller" -ForegroundColor Cyan
        exit 2
    }

    $issScript = Join-Path $PSScriptRoot "installer\CrackerBlock_Setup.iss"
    New-Item -ItemType Directory -Path $InstallerOutputDir -Force | Out-Null

    $checksumLines = New-Object System.Collections.Generic.List[string]
    foreach ($m in $modesToBuild) {
        $srcDir = $builtTargets[$m]
        Write-Host "Compiling CrackerBlock_Setup_v${AppVersion}_${m}.exe..." -ForegroundColor Cyan
        & $iscc "/DAppVersion=$AppVersion" "/DInstallerMode=$m" "/DSourceDir=$srcDir" "/DOutputBaseDir=$InstallerOutputDir" $issScript
        if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed for $m edition." }

        $exePath = Join-Path $InstallerOutputDir "CrackerBlock_Setup_v${AppVersion}_${m}.exe"
        if (Test-Path $exePath) {
            $hash = (Get-FileHash -Path $exePath -Algorithm SHA256).Hash.ToLowerInvariant()
            $sizeMb = [Math]::Round((Get-Item $exePath).Length / 1MB, 2)
            $checksumLines.Add("$hash  CrackerBlock_Setup_v${AppVersion}_${m}.exe")
            Write-Host "  [OK] $exePath ($sizeMb MB)" -ForegroundColor Green
            Write-Host "       SHA-256: $hash" -ForegroundColor DarkGray
        }
    }

    if ($checksumLines.Count -gt 0) {
        $sumFile = Join-Path $InstallerOutputDir "SHA256SUMS.txt"
        [System.IO.File]::WriteAllText($sumFile, ($checksumLines -join "`r`n") + "`r`n", (New-Object System.Text.UTF8Encoding($false)))
        Write-Host "  [OK] Wrote checksums to $sumFile" -ForegroundColor Green
    }
}

Write-Host ""
Write-Host "========================================================" -ForegroundColor Green
Write-Host "  CrackerBlock v$AppVersion packaging complete!" -ForegroundColor Green
Write-Host "========================================================" -ForegroundColor Green
