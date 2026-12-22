param([Parameter(Mandatory)][string]$Repo)
$ErrorActionPreference = 'Stop'
if (!$env:JAVA_HOME) { $env:JAVA_HOME = "$Repo/toolchain/jdk-17" }
$sdkRoot = $env:ANDROID_SDK_ROOT
if (!$sdkRoot) { $sdkRoot = $env:ANDROID_HOME }
if (!$sdkRoot) { $sdkRoot = "$Repo/toolchain/android-sdk" }
if (!(Test-Path -LiteralPath "$env:JAVA_HOME/bin/javac.exe")) { throw 'Set JAVA_HOME to JDK 17' }
$env:PATH = "$env:JAVA_HOME/bin;" + $env:PATH
$tools = "$sdkRoot/build-tools/35.0.0"
$platform = "$sdkRoot/platforms/android-35/android.jar"
if (!(Test-Path -LiteralPath "$tools/aapt2.exe") -or !(Test-Path -LiteralPath $platform)) {
    throw 'Install Android SDK Platform 35 and Build Tools 35.0.0. Set ANDROID_HOME or ANDROID_SDK_ROOT.'
}
