$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repo = (Resolve-Path "$PSScriptRoot/../..").Path
. "$PSScriptRoot/../android-env.ps1" -Repo $repo

$work = "$repo/tmp/dmm-hub"
New-Item -ItemType Directory -Force $work | Out-Null
$key = "$work/debug.keystore"
if (!(Test-Path $key)) {
    keytool -genkeypair -keystore $key -storepass android -keypass android -alias androiddebugkey -keyalg RSA -keysize 2048 -validity 10000 -dname "CN=DMM"
}
foreach ($name in 'bridge','viewer') {
    $source = "$PSScriptRoot/$name"
    $out = "$work/$name-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Force "$out/classes" | Out-Null
    $resources = @()
    if (Test-Path "$source/res") {
        & "$tools/aapt2.exe" compile --dir "$source/res" -o "$out/resources.zip"
        $resources += "$out/resources.zip"
    }
    & "$tools/aapt2.exe" link -I $platform --manifest "$source/AndroidManifest.xml" --min-sdk-version 31 --target-sdk-version 33 -o "$out/base.apk" @resources
    $files = @((Get-ChildItem "$source/*.java").FullName)
    javac -encoding UTF-8 --release 11 -classpath $platform -d "$out/classes" @files
    $classes = @((Get-ChildItem "$out/classes" -Recurse -Filter *.class).FullName)
    & "$tools/d8.bat" --min-api 31 --lib $platform --output $out @classes
    jar uf "$out/base.apk" -C $out classes.dex
    & "$tools/zipalign.exe" -f 4 "$out/base.apk" "$out/aligned.apk"
    & "$tools/apksigner.bat" sign --ks $key --ks-pass pass:android --out "$work/$name.apk" "$out/aligned.apk"
    & "$tools/apksigner.bat" verify "$work/$name.apk"
}
