param([Parameter(Mandatory)][string]$Device)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$repo=(Resolve-Path "$PSScriptRoot/../..").Path
. "$PSScriptRoot/../android-env.ps1" -Repo $repo
$work="$repo/tmp/dmm-hub"
$main=Get-ChildItem "$work/bridge-*" -Directory | Sort-Object LastWriteTime -Descending | Select-Object -First 1
$out="$work/checks"
New-Item -ItemType Directory -Force "$out/classes" | Out-Null
& "$tools/aapt2.exe" link -I $platform --manifest "$PSScriptRoot/tests/AndroidManifest.xml" -o "$out/base.apk"
javac -encoding UTF-8 --release 11 -classpath "$platform;$($main.FullName)/classes" -d "$out/classes" "$PSScriptRoot/tests/Checks.java"
& "$tools/d8.bat" --min-api 31 --lib $platform --output $out "$out/classes/com/rikifam/zt300ab/bridge/Checks.class"
jar uf "$out/base.apk" -C $out classes.dex
& "$tools/zipalign.exe" -f 4 "$out/base.apk" "$out/aligned.apk"
& "$tools/apksigner.bat" sign --ks "$work/debug.keystore" --ks-pass pass:android --out "$out/checks.apk" "$out/aligned.apk"
adb -s $Device install -r -g "$work/bridge.apk"
adb -s $Device install -r -g "$out/checks.apk"
adb -s $Device shell am instrument -w com.rikifam.zt300ab.checks/com.rikifam.zt300ab.bridge.Checks
