$ErrorActionPreference = "Stop"

$nativeDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$gpp = if ($env:GPP_PATH -and (Test-Path $env:GPP_PATH)) {
    $env:GPP_PATH
} else {
    $cmd = Get-Command "g++" -ErrorAction SilentlyContinue
    if ($cmd) { $cmd.Source } else { throw "g++ (MinGW-w64) not found in PATH. Set GPP_PATH or install w64devkit/mingw-w64." }
}

$outDll = Join-Path $nativeDir "OpenKeyEngine.dll"
$srcs = @(
    "$nativeDir\OpenKeyEngineBridge.cpp",
    "$nativeDir\engine\Engine.cpp",
    "$nativeDir\engine\Vietnamese.cpp",
    "$nativeDir\engine\Macro.cpp",
    "$nativeDir\engine\SmartSwitchKey.cpp",
    "$nativeDir\engine\ConvertTool.cpp"
)

& $gpp -std=c++14 -O2 -shared -static -static-libgcc -static-libstdc++ -D_WIN32 -DWIN32_LEAN_AND_MEAN -DUNICODE -D_UNICODE "-I$nativeDir\engine" @srcs -o $outDll "-Wl,--kill-at"
if ($LASTEXITCODE -ne 0) { throw "g++ failed with exit code $LASTEXITCODE" }

Write-Host "Built DLL: $outDll"
Get-Item $outDll | Select-Object Name, Length
