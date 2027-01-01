# Build dist\TodayPanel-<version>-Setup.exe from publish\ (run `dotnet publish` first).
# Pure ASCII on purpose: PowerShell 5.1 parses non-BOM UTF-8 scripts as ANSI.
param([string]$PublishDirectory)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$proj = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$pub = Join-Path $proj 'publish'
if ($PublishDirectory) { $pub = (Resolve-Path -LiteralPath $PublishDirectory).ProviderPath }
if (Test-Path -LiteralPath (Join-Path $pub 'Try-Preview.cmd')) { throw 'Use a clean release folder without preview scripts.' }
$pubExe = Join-Path $pub 'TodayPanel.exe'
if (-not (Test-Path -LiteralPath $pubExe)) {
    throw "publish\TodayPanel.exe not found. Run: dotnet publish -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o publish"
}

foreach ($required in 'COPYRIGHT.txt','licenses/dotnet-LICENSE.txt','licenses/desktop-LICENSE.txt','licenses/dotnet-THIRD-PARTY-NOTICES.txt') {
    if (-not (Test-Path -LiteralPath (Join-Path $pub $required) -PathType Leaf)) { throw "Missing notice: $required" }
}

$src = Join-Path $proj 'tools\installer'
$payload = Join-Path $src 'payload.zip'
if (Test-Path -LiteralPath $payload) { Remove-Item -LiteralPath $payload -Force }
[System.IO.Compression.ZipFile]::CreateFromDirectory($pub, $payload, [System.IO.Compression.CompressionLevel]::Optimal, $false)

$dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }
$out = Join-Path $src 'bin\setup-out'

& $dotnet publish (Join-Path $src 'TodayPanelSetup.csproj') -c Release -o $out
if ($LASTEXITCODE -ne 0) { throw "installer publish failed ($LASTEXITCODE)" }

$csproj = Get-Content -Raw -LiteralPath (Join-Path $proj 'TodayPanel.csproj')
if ($csproj -match '<Version>([^<]+)</Version>') { $version = $Matches[1] } else { $version = '0.0.0' }
$dist = Join-Path $proj 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$target = Join-Path $dist ("TodayPanel-$version-Setup.exe")
Copy-Item -LiteralPath (Join-Path $out 'TodayPanel-Setup.exe') -Destination $target -Force
Write-Host ("Setup built: " + $target + "  (" + [math]::Round((Get-Item -LiteralPath $target).Length / 1MB, 1) + " MB)")
