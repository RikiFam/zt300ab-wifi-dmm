param([Parameter(Mandatory)][string]$Localization)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = (Resolve-Path "$PSScriptRoot/../../..").Path
. "$PSScriptRoot/../../android-env.ps1" -Repo $repo

$work = "$Localization/work"
$out = "$repo/tmp/dmm-hub/update-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force "$out/classes" | Out-Null
& java -jar "$work/apktool.jar" d -p "$work/apk-framework" -o "$out/app" "$Localization/outputs/e-Bull-RU.apk"
python "$PSScriptRoot/patch.py" "$out/app"
javac -encoding UTF-8 --release 11 -classpath $platform -d "$out/classes" "$PSScriptRoot/Source.java"
$classes = @((Get-ChildItem "$out/classes" -Recurse -Filter *.class).FullName)
& "$tools/d8.bat" --min-api 26 --lib $platform --output $out @classes
Copy-Item "$out/classes.dex" "$out/app/classes2.dex"
java -jar "$work/apktool.jar" b -p "$work/apk-framework" -o "$out/app.apk" "$out/app"
& "$tools/zipalign.exe" -f 4 "$out/app.apk" "$out/aligned.apk"
$apk = "$repo/tmp/dmm-hub/e-Bull-WiFi.apk"
java -jar "$tools/lib/apksigner.jar" sign --ks "$work/ebull-local.p12" --ks-pass env:EBULL_STORE_PASS --out $apk "$out/aligned.apk"
java -jar "$tools/lib/apksigner.jar" verify $apk
