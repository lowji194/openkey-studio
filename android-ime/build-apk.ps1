$ErrorActionPreference = "Stop"

$projDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$androidHome = $env:ANDROID_HOME
if ([string]::IsNullOrWhiteSpace($androidHome)) { $androidHome = $env:ANDROID_SDK_ROOT }
if ([string]::IsNullOrWhiteSpace($androidHome) -or -not (Test-Path $androidHome)) {
    throw "Set ANDROID_HOME (or ANDROID_SDK_ROOT) pointing to your Android SDK before building APK."
}

$btDir = Get-ChildItem "$androidHome\build-tools" -Directory | Sort-Object Name -Descending | Select-Object -First 1
if (-not $btDir) { throw "No Android build-tools found under $androidHome\build-tools." }
$platDir = Get-ChildItem "$androidHome\platforms" -Directory | Sort-Object Name -Descending | Select-Object -First 1
if (-not $platDir) { throw "No Android platform found under $androidHome\platforms." }

$androidJar = Join-Path $platDir.FullName "android.jar"
$aapt2 = Join-Path $btDir.FullName "aapt2.exe"
$d8Jar = Join-Path $btDir.FullName "lib\d8.jar"
$zipalign = Join-Path $btDir.FullName "zipalign.exe"
$apksignerJar = Join-Path $btDir.FullName "lib\apksigner.jar"

$jdkBin = if ($env:JAVA_HOME) { Join-Path $env:JAVA_HOME "bin" } else { "" }
$javac = if ($jdkBin -and (Test-Path "$jdkBin\javac.exe")) { "$jdkBin\javac.exe" } else { "javac" }
$java = if ($jdkBin -and (Test-Path "$jdkBin\java.exe")) { "$jdkBin\java.exe" } else { "java" }
$jarExe = if ($jdkBin -and (Test-Path "$jdkBin\jar.exe")) { "$jdkBin\jar.exe" } else { "jar" }
$keytool = if ($jdkBin -and (Test-Path "$jdkBin\keytool.exe")) { "$jdkBin\keytool.exe" } else { "keytool" }

$build = Join-Path $projDir "build"
if (Test-Path $build) { Remove-Item -Recurse -Force $build }
New-Item -ItemType Directory -Force -Path "$build\classes", "$build\dex" | Out-Null

# 1. Compile resources & link base APK
& $aapt2 compile --dir "$projDir\res" -o "$build\res.zip"
& $aapt2 link -o "$build\unsigned.apk" -I $androidJar --manifest "$projDir\AndroidManifest.xml" "$build\res.zip"

# 2. Compile Java -> class -> classes.dex
& $javac -source 1.8 -target 1.8 -encoding UTF-8 -cp $androidJar -d "$build\classes" "$projDir\src\com\ldvn\ime\LdVnImeService.java"
$classFiles = Get-ChildItem "$build\classes" -Filter "*.class" -Recurse | ForEach-Object { $_.FullName }
& $java -cp $d8Jar com.android.tools.r8.D8 --min-api 21 --lib $androidJar --output "$build\dex" @classFiles

# 3. Pack classes.dex into APK, zipalign, sign
Push-Location "$build\dex"
& $jarExe uf "$build\unsigned.apk" "classes.dex"
Pop-Location

& $zipalign -f -p 4 "$build\unsigned.apk" "$build\aligned.apk"

$ks = Join-Path $projDir "debug-build.keystore"
if (-not (Test-Path $ks)) {
    & $keytool -genkeypair -noprompt -keystore $ks -storepass openkeyime -keypass openkeyime -alias openkeyime -keyalg RSA -keysize 2048 -validity 10000 -dname "CN=OpenKey Studio IME, O=TheLoi Studio, C=VN" | Out-Null
}

$outApk = Join-Path $projDir "LdVnIme.apk"
& $java -jar $apksignerJar sign --ks $ks --ks-pass pass:openkeyime --key-pass pass:openkeyime --ks-key-alias openkeyime --out $outApk "$build\aligned.apk"
& $java -jar $apksignerJar verify $outApk
Write-Host "Built APK: $outApk"
