param(
    [string]$AdbPath = "",
    [string]$Serial = "",
    [switch]$InstallMagiskModule
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Split-Path -Parent $scriptDir

$apkCandidates = @(
    (Join-Path $scriptDir "LdVnIme.apk"),
    (Join-Path $scriptDir "LdVnIme-v1.0.0.apk"),
    (Join-Path $scriptDir "Assets\LdVnIme.apk"),
    (Join-Path $rootDir "android-ime\LdVnIme.apk")
)
$apkPath = $apkCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $apkPath) {
    throw "Khong tim thay file LdVnIme.apk."
}

function Find-EmulatorAdb {
    $candidates = @()
    $procChecks = @(
        @{ Proc = "dnplayer"; Adb = @("adb.exe") },
        @{ Proc = "Nox"; Adb = @("nox_adb.exe", "adb.exe") },
        @{ Proc = "MuMuPlayer"; Adb = @("adb.exe") },
        @{ Proc = "MuMuNxDevice"; Adb = @("adb.exe") },
        @{ Proc = "HD-Player"; Adb = @("HD-Adb.exe", "adb.exe") },
        @{ Proc = "MEmu"; Adb = @("adb.exe") }
    )
    foreach ($entry in $procChecks) {
        $procs = Get-Process -Name $entry.Proc -ErrorAction SilentlyContinue
        foreach ($p in $procs) {
            try {
                $exeDir = Split-Path -Parent $p.Path
                $parentDir = Split-Path -Parent $exeDir
                foreach ($d in @($exeDir, (Join-Path $exeDir "bin"), (Join-Path $exeDir "shell"), (Join-Path $exeDir "nx_main"), $parentDir, (Join-Path $parentDir "shell"), (Join-Path $parentDir "nx_main"))) {
                    if ($d -and (Test-Path $d)) {
                        foreach ($adbName in $entry.Adb) {
                            $cand = Join-Path $d $adbName
                            if (Test-Path $cand) { $candidates += $cand }
                        }
                    }
                }
            } catch {}
        }
    }
    $adbCmd = Get-Command adb -ErrorAction SilentlyContinue
    if ($adbCmd) { $candidates += $adbCmd.Source }
    return ($candidates | Select-Object -Unique | Select-Object -First 1)
}

if ([string]::IsNullOrWhiteSpace($AdbPath)) {
    $AdbPath = Find-EmulatorAdb
}
if ([string]::IsNullOrWhiteSpace($AdbPath) -or -not (Test-Path $AdbPath)) {
    throw "Khong tim thay adb.exe / nox_adb.exe. Hay mo gia lap truoc khi chay script hoac truyen tham so -AdbPath."
}

Write-Host "Su dung ADB: $AdbPath" -ForegroundColor Cyan

# Thu ket noi cac cong pho bien cua Nox/MuMu/MEmu/BlueStacks neu chua co thiet bi
$rawDevices = & $AdbPath devices
$online = @($rawDevices | Select-String "^\S+\s+device$" | ForEach-Object { ($_ -split "\s+")[0] })
if ($online.Count -eq 0) {
    foreach ($ep in @("127.0.0.1:62001", "127.0.0.1:16384", "127.0.0.1:7555", "127.0.0.1:5555", "127.0.0.1:21503")) {
        & $AdbPath connect $ep 2>$null | Out-Null
    }
    $rawDevices = & $AdbPath devices
    $online = @($rawDevices | Select-String "^\S+\s+device$" | ForEach-Object { ($_ -split "\s+")[0] })
}

if ($online.Count -eq 0) {
    throw "Chua phat hien gia lap nao dang chay. Hay bat ADB Debugging trong cai dat gia lap roi thu lai."
}

$targets = if (-not [string]::IsNullOrWhiteSpace($Serial)) { @($Serial) } else { $online }
foreach ($dev in $targets) {
    Write-Host "`nDang cai dat cho thiet bi: $dev" -ForegroundColor Yellow
    & $AdbPath -s $dev install -r $apkPath
    & $AdbPath -s $dev shell "ime enable com.ldvn.ime/.LdVnImeService"
    & $AdbPath -s $dev shell "ime set com.ldvn.ime/.LdVnImeService"
    & $AdbPath -s $dev forward tcp:28991 tcp:28991

    if ($InstallMagiskModule) {
        $prop = Join-Path $rootDir "magisk-module\module.prop"
        $sh = Join-Path $rootDir "magisk-module\service.sh"
        if ((Test-Path $prop) -and (Test-Path $sh)) {
            & $AdbPath -s $dev shell "su -c 'mkdir -p /data/adb/modules/ldvn_ime && chmod 755 /data/adb/modules/ldvn_ime'"
            & $AdbPath -s $dev push $prop /data/local/tmp/ldvn_module.prop
            & $AdbPath -s $dev push $sh /data/local/tmp/ldvn_service.sh
            & $AdbPath -s $dev shell "su -c 'cp /data/local/tmp/ldvn_module.prop /data/adb/modules/ldvn_ime/module.prop && cp /data/local/tmp/ldvn_service.sh /data/adb/modules/ldvn_ime/service.sh && chmod 644 /data/adb/modules/ldvn_ime/module.prop && chmod 755 /data/adb/modules/ldvn_ime/service.sh && rm -f /data/local/tmp/ldvn_*'"
            Write-Host "Da nap module Magisk giu ban phim tu dong khi reboot." -ForegroundColor Green
        }
    }
    Write-Host "Hoan tat cho $dev!" -ForegroundColor Green
}
