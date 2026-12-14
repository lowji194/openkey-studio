$ErrorActionPreference = "Stop"

Write-Host "=== Cai dat OpenKey Studio ===" -ForegroundColor Cyan

$srcDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not (Test-Path (Join-Path $srcDir "OpenKeyStudio.exe"))) {
    $parent = Split-Path -Parent $srcDir
    if (Test-Path (Join-Path $parent "OpenKeyStudio.exe")) { $srcDir = $parent }
}

$exeSrc = Join-Path $srcDir "OpenKeyStudio.exe"
if (-not (Test-Path $exeSrc)) {
    throw "Khong tim thay OpenKeyStudio.exe trong thu muc cai dat."
}

$installDir = Join-Path $env:LOCALAPPDATA "Programs\OpenKeyStudio"
Stop-Process -Name OpenKeyStudio -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

if (-not (Test-Path $installDir)) {
    New-Item -ItemType Directory -Force -Path $installDir | Out-Null
}

Get-ChildItem $srcDir -File | Where-Object { $_.Name -notin @("CaiDat-OpenKeyStudio.bat", "Install-OpenKeyStudio.ps1") } | ForEach-Object {
    Copy-Item $_.FullName -Destination $installDir -Force
}

$assetsSrc = Join-Path $srcDir "Assets"
if (Test-Path $assetsSrc) {
    $assetsDst = Join-Path $installDir "Assets"
    New-Item -ItemType Directory -Force -Path $assetsDst | Out-Null
    Copy-Item "$assetsSrc\*" -Destination $assetsDst -Recurse -Force
}

$installedExe = Join-Path $installDir "OpenKeyStudio.exe"
$wsh = New-Object -ComObject WScript.Shell

# Desktop Shortcut
$desktopLnk = Join-Path ([Environment]::GetFolderPath("Desktop")) "OpenKey Studio.lnk"
$sc1 = $wsh.CreateShortcut($desktopLnk)
$sc1.TargetPath = $installedExe
$sc1.WorkingDirectory = $installDir
$sc1.IconLocation = "$installedExe,0"
$sc1.Save()

# Start Menu Shortcut
$startMenuDir = Join-Path ([Environment]::GetFolderPath("Programs")) "OpenKey Studio"
New-Item -ItemType Directory -Force -Path $startMenuDir | Out-Null
$startLnk = Join-Path $startMenuDir "OpenKey Studio.lnk"
$sc2 = $wsh.CreateShortcut($startLnk)
$sc2.TargetPath = $installedExe
$sc2.WorkingDirectory = $installDir
$sc2.IconLocation = "$installedExe,0"
$sc2.Save()

Write-Host "Da cai dat thanh cong vao: $installDir" -ForegroundColor Green
Write-Host "Da tao shortcut tren Desktop & Start Menu." -ForegroundColor Green
Start-Process -FilePath $installedExe
