param([string]$Config = (Join-Path $PSScriptRoot '../config.local.json'))
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$next = Get-Content -LiteralPath $Config -Raw -Encoding UTF8 | ConvertFrom-Json
if ($next.meterAddress -notmatch '^(?:[0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}$' -or $next.meterAddress -eq 'AA:BB:CC:DD:EE:FF') {
    throw 'Set the actual meterAddress in config.local.json'
}
if ($next.lanPrefix -notmatch '^([0-9]{1,3}\.){3}$') { throw 'lanPrefix must describe an IPv4 /24 LAN, ending in a dot' }
$address = [System.Net.IPAddress]::Parse($next.hubAddress)
if ($address.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork -or !$next.hubAddress.StartsWith($next.lanPrefix)) {
    throw 'hubAddress must be an IPv4 address inside lanPrefix'
}
$previousPath = Join-Path $root 'config.example.json'
$statePath = Join-Path $root 'tmp/config.applied.json'
if (Test-Path -LiteralPath $statePath) { $previousPath = $statePath }
$previous = Get-Content -LiteralPath $previousPath -Raw -Encoding UTF8 | ConvertFrom-Json
$files = Get-ChildItem (Join-Path $root 'tools/dmm-hub'),(Join-Path $root 'tools/dmm-windows') -File -Recurse |
    Where-Object Extension -in '.java','.cs','.py','.md'
foreach ($file in $files) {
    $text = [System.IO.File]::ReadAllText($file.FullName)
    $text = $text.Replace([string]$previous.meterAddress, $next.meterAddress.ToUpperInvariant())
    $text = $text.Replace([string]$previous.hubAddress, [string]$next.hubAddress)
    $text = $text.Replace([string]$previous.lanPrefix, [string]$next.lanPrefix)
    [System.IO.File]::WriteAllText($file.FullName, $text, [System.Text.UTF8Encoding]::new($false))
}
New-Item -ItemType Directory -Force (Join-Path $root 'tmp') | Out-Null
$next | ConvertTo-Json | Set-Content -LiteralPath $statePath -Encoding UTF8
Write-Output 'Source settings updated. Rebuild Android and Windows clients. Personal source edits must stay out of public commits.'
