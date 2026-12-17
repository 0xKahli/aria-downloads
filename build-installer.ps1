# Builds artifacts\AriaDownloadsSetup-<version>-x64.exe: one file that contains the app,
# the .NET runtime it needs and aria2, so users just run it, with nothing else to install.
#
#   powershell -ExecutionPolicy Bypass -File build-installer.ps1
param([string]$Configuration = "Release")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$artifacts = Join-Path $PSScriptRoot "artifacts"
$appOut    = Join-Path $artifacts "app"
$payload   = Join-Path $artifacts "payload.zip"
$setupOut  = Join-Path $artifacts "setup"

if (Test-Path $artifacts) { Remove-Item -Recurse -Force $artifacts }
New-Item -ItemType Directory $artifacts | Out-Null

if (-not (Test-Path "assets\app.ico")) { & "$PSScriptRoot\tools\make-icon.ps1" }

$common = @("-c", $Configuration, "-r", "win-x64", "--self-contained", "true",
            "-p:DebugType=none", "-p:SatelliteResourceLanguages=en", "-nologo", "-v", "q")

Write-Host "1/4  Publishing the app (self-contained: includes the .NET runtime)..." -ForegroundColor Cyan
dotnet publish AriaDownloader\AriaDownloader.csproj @common -o $appOut
if ($LASTEXITCODE) { throw "App publish failed" }

Write-Host "2/4  Bundling aria2..." -ForegroundColor Cyan
$aria2 = Join-Path $appOut "aria2"
New-Item -ItemType Directory $aria2 | Out-Null
Copy-Item third_party\aria2\* $aria2
if (-not (Test-Path (Join-Path $aria2 "aria2c.exe"))) { throw "third_party\aria2\aria2c.exe is missing" }

Write-Host "3/4  Compressing payload..." -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($appOut, $payload, [System.IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host "4/4  Building the setup program..." -ForegroundColor Cyan
dotnet publish Setup\Setup.csproj @common -o $setupOut `
    -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
if ($LASTEXITCODE) { throw "Setup publish failed" }

$version = (Get-Item (Join-Path $setupOut "AriaDownloadsSetup.exe")).VersionInfo.ProductVersion.Split('+')[0]
$final = Join-Path $artifacts "AriaDownloadsSetup-$version-x64.exe"
Move-Item (Join-Path $setupOut "AriaDownloadsSetup.exe") $final
Remove-Item -Recurse -Force $setupOut

$mb = [Math]::Round((Get-Item $final).Length / 1MB, 1)
Write-Host "`nDone: $final ($mb MB)" -ForegroundColor Green
