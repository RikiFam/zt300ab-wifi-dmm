param(
    [Parameter(Mandatory)][string]$Compiled,
    [Parameter(Mandatory)][string]$Compiler
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$repo=(Resolve-Path "$PSScriptRoot/../..").Path
$stage="$repo/tmp/release-stage-0.2.0"
$out="$repo/dist/v0.2.0"
if(Test-Path -LiteralPath $stage){throw 'Use a fresh staging directory'}
New-Item -ItemType Directory -Force $stage,$out | Out-Null
$Compiled=(Resolve-Path -LiteralPath $Compiled).Path
foreach($file in Get-ChildItem -LiteralPath $Compiled -Recurse -File){
    $relative=[System.IO.Path]::GetRelativePath($Compiled,$file.FullName)
    $keep=$file.Extension -eq '.dll' -or $relative -in @('BluetoothDMM.exe','BluetoothDMM.exe.config','Windows.winmd')
    if(!$keep){continue}
    $dest=Join-Path $stage $relative
    New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
    Copy-Item -LiteralPath $file.FullName -Destination $dest
}
Copy-Item "$repo/LICENSE","$repo/THIRD_PARTY_NOTICES.md" -Destination $stage
$upstream=(Resolve-Path "$Compiled/../../../../LICENSE").Path
Copy-Item -LiteralPath $upstream -Destination "$stage/UPSTREAM-LICENSE.txt"
Copy-Item "$PSScriptRoot/START-HERE.txt" $stage
$zip="$out/ZT300AB-WiFi-DMM-0.2.0-Portable.zip"
Compress-Archive -LiteralPath (Get-ChildItem -LiteralPath $stage).FullName -DestinationPath $zip
Copy-Item "$repo/tmp/dmm-hub/bridge.apk" "$out/ZT300AB-Android-Bridge-0.2.0.apk"
& $Compiler "/DPayload=$stage" "/DOutput=$out" "$PSScriptRoot/windows.iss"
$manifest=Get-ChildItem -LiteralPath $out -File | Sort-Object Name | ForEach-Object {
    (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+$_.Name
}
$manifest | Set-Content "$out/SHA256SUMS.txt" -Encoding ascii
Write-Output $out
