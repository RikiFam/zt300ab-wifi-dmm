[CmdletBinding()]
param([switch]$StageOnly)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$work = Join-Path $root 'tmp\dmm-windows'
if ($env:DMM_BUILD_ROOT) { $work = [System.IO.Path]::GetFullPath($env:DMM_BUILD_ROOT) }
$output = Join-Path $root 'build\dmm-windows'
New-Item -ItemType Directory -Force -Path $work, $output | Out-Null

function Get-Archive($Uri, $Path, $Sha256) {
    if (!(Test-Path -LiteralPath $Path)) {
        & curl.exe -fLsS --max-time 120 $Uri -o "$Path.download"
        if ($LASTEXITCODE) { throw "Download failed: $Uri" }
        if ((Get-FileHash -LiteralPath "$Path.download").Hash -ne $Sha256) { throw "Invalid checksum: $Uri" }
        Move-Item -LiteralPath "$Path.download" -Destination $Path -Force
    }
    if ((Get-FileHash -LiteralPath $Path).Hash -ne $Sha256) { throw "Invalid checksum: $Path" }
}

$revision = 'WPFRelease1.28'
$archive = Join-Path $work 'upstream.zip'
Get-Archive "https://codeload.github.com/webspiderteam/Bluetooth-DMM-For-Windows/zip/refs/tags/$revision" $archive '17EC724AE9587D0E0834CD4113D5EFC19AC61F57437FA21B84AAA840ECB8BC21'
$framework = Join-Path $work 'net472.zip'
Get-Archive 'https://api.nuget.org/v3-flatcontainer/microsoft.netframework.referenceassemblies.net472/1.0.3/microsoft.netframework.referenceassemblies.net472.1.0.3.nupkg' $framework 'FFA0A5570A39F911399164D0581FFDDEF99B5E3DFBAA5F220E5CE22969BCF57C'

$refRoot = Join-Path $work 'net472'
if (!(Test-Path -LiteralPath (Join-Path $refRoot 'build/.NETFramework/v4.7.2/System.Web.Extensions.dll'))) {
    Expand-Archive -LiteralPath $framework -DestinationPath $refRoot -Force
}
$source = Join-Path $work ('run-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
Expand-Archive -LiteralPath $archive -DestinationPath $source
$upstream = Join-Path $source "Bluetooth-DMM-For-Windows-$revision"
& python (Join-Path $PSScriptRoot 'apply.py') $upstream
if ($LASTEXITCODE) { throw 'Unable to apply local changes' }

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$msbuild = (& $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\Current\Bin\MSBuild.exe' | Select-Object -First 1)
if (!$msbuild) { throw 'Visual Studio Build Tools with MSBuild is required' }
$csc = Join-Path (Split-Path $msbuild) 'Roslyn\csc.exe'
$testExe = Join-Path $source 'HistoryTests.exe'
& $csc /nologo /target:exe /r:System.Web.Extensions.dll "/out:$testExe" (Join-Path $PSScriptRoot 'MeasurementHistory.cs') (Join-Path $PSScriptRoot 'HistoryTests.cs')
if ($LASTEXITCODE) { throw 'Unable to compile the history tests' }
& $testExe (Join-Path $source 'test-data')
if ($LASTEXITCODE) { throw 'History tests failed' }

$wpf = Join-Path $upstream 'BluetoothDMM WPF'
$project = Join-Path $wpf 'BluetoothDMM\BluetoothDMM.csproj'
$env:NUGET_PACKAGES = Join-Path $work 'nuget-global'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $work 'nuget-http'
& $msbuild $project -t:Restore -p:RestorePackagesConfig=true "-p:SolutionDir=$wpf/" -v:minimal
if ($LASTEXITCODE) { throw 'NuGet restore failed' }

$testMqttExe = Join-Path $source 'LocalMqttTests.exe'
$mqttDll = Join-Path $wpf 'packages\MQTTnet.4.1.0.247\lib\net461\MQTTnet.dll'
Copy-Item -LiteralPath $mqttDll -Destination $source
& $csc /nologo /target:exe /r:System.Web.Extensions.dll "/r:$mqttDll" "/out:$testMqttExe" (Join-Path $PSScriptRoot 'MeasurementHistory.cs') (Join-Path $PSScriptRoot 'LocalMqttBroker.cs') (Join-Path $PSScriptRoot 'LocalMqttTests.cs')
if ($LASTEXITCODE) { throw 'Unable to compile the local MQTT tests' }
& $testMqttExe
if ($LASTEXITCODE) { throw 'Local MQTT tests failed' }

$satellites = Join-Path $PSScriptRoot 'SatelliteAssemblies.targets'
$winrt = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\System.Runtime.WindowsRuntime.dll'
if (!(Test-Path -LiteralPath $winrt)) { throw 'Windows .NET Framework WinRT runtime assembly not found' }
& $msbuild $project -t:Build -p:Configuration=Release -p:DebugType=None -p:DebugSymbols=false -p:SignManifests=false -p:DoNotReferenceWinRT=true "-p:WinRtFrameworkAssembly=$winrt" "-p:TargetFrameworkRootPath=$refRoot/build/" "-p:CustomAfterMicrosoftCommonTargets=$satellites" -v:minimal
if ($LASTEXITCODE) { throw 'Bluetooth DMM build failed' }

$compiled = Join-Path $wpf 'BluetoothDMM\bin\Portable'
if (!(Test-Path -LiteralPath (Join-Path $compiled 'ru\BluetoothDMM.resources.dll'))) { throw 'Russian resources did not build' }
if ($StageOnly) {
    Write-Output (Join-Path $compiled 'BluetoothDMM.exe')
    return
}
Get-ChildItem -LiteralPath $compiled | Copy-Item -Destination $output -Recurse -Force
Set-Content -LiteralPath (Join-Path $output 'history-location.txt') -Value $root -Encoding utf8
Copy-Item -LiteralPath (Join-Path $upstream 'LICENSE') -Destination $output -Force
Write-Output (Join-Path $output 'BluetoothDMM.exe')
