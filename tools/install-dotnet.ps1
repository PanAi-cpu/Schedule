# Installs the .NET 8 SDK into %USERPROFILE%\.dotnet (user-local, no admin required),
# then sets user-level DOTNET_ROOT / PATH so framework-dependent exes resolve the runtime.
# (The official dotnet-install.ps1 script failed to resolve the release index on the dev machine,
#  so this downloads the official zip directly.)
$ErrorActionPreference = 'Stop'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$version = '8.0.428'
$url = "https://builds.dotnet.microsoft.com/dotnet/Sdk/$version/dotnet-sdk-$version-win-x64.zip"
$dir = Join-Path $env:USERPROFILE '.dotnet'
$zip = Join-Path $env:TEMP "dotnet-sdk-$version.zip"

if (-not (Test-Path (Join-Path $dir 'dotnet.exe'))) {
    Write-Output "downloading $url ..."
    Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    Write-Output 'extracting ...'
    Expand-Archive -Path $zip -DestinationPath $dir -Force
    Remove-Item $zip -ErrorAction SilentlyContinue
}

[Environment]::SetEnvironmentVariable('DOTNET_ROOT', $dir, 'User')
$path = [Environment]::GetEnvironmentVariable('Path', 'User')
if ($path -notlike "*$dir*") { [Environment]::SetEnvironmentVariable('Path', "$dir;$path", 'User') }

& (Join-Path $dir 'dotnet.exe') --version
