<#
.SYNOPSIS
    Builds Modal and its installer.

.DESCRIPTION
    1. Publishes the launcher as a self-contained Windows app (no .NET install needed), precompiled
       (ReadyToRun): measured on 2026-10-22, the first frame comes about 2.3x sooner (3.3 s to 1.4 s) with
       about a quarter less CPU at start-up and the same memory, for ~50 MB more on disk.
    2. Zips it (also kept as a portable build).
    3. Publishes ModalSetup.exe with that zip embedded.
    4. Builds the Linux AppImage (build-appimage.ps1).

    Output: artifacts\ModalSetup.exe, artifacts\Modal-portable.zip and artifacts\Modal-x86_64.AppImage

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File build\build.ps1
#>
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression.FileSystem

$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root "artifacts"
$appOut = Join-Path $artifacts "app"
$setupOut = Join-Path $artifacts "setup"
$payload = Join-Path $artifacts "payload.zip"

function Step($text) { Write-Host "`n==> $text" -ForegroundColor Cyan }

# Only what this build makes is replaced: anything else kept in artifacts (the demo video, its thumbnails) stays.
New-Item -ItemType Directory -Force $artifacts | Out-Null
foreach ($made in $appOut, $setupOut, $payload, (Join-Path $artifacts "ModalSetup.exe"), (Join-Path $artifacts "Modal-portable.zip")) {
    if (Test-Path $made) { Remove-Item $made -Recurse -Force }
}

Step "Publishing Modal ($Runtime, $Configuration)"
dotnet publish (Join-Path $root "src\Modal\Modal.csproj") `
    -c $Configuration -r $Runtime --self-contained true `
    -p:PublishSingleFile=true `
    -p:EnableCompressionInSingleFile=false `
    -p:IncludeNativeLibrariesForSelfExtract=false `
    -p:PublishReadyToRun=true `
    -p:DebugType=none `
    -o $appOut
if ($LASTEXITCODE -ne 0) { throw "Publishing Modal failed" }

Step "Packing the app"
[System.IO.Compression.ZipFile]::CreateFromDirectory($appOut, $payload, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Copy-Item $payload (Join-Path $artifacts "Modal-portable.zip")

Step "Publishing ModalSetup.exe"
dotnet publish (Join-Path $root "src\Modal.Installer\Modal.Installer.csproj") `
    -c $Configuration -r $Runtime --self-contained true `
    -p:PublishSingleFile=true `
    -p:EnableCompressionInSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    "-p:PayloadPath=$payload" `
    -o $setupOut
if ($LASTEXITCODE -ne 0) { throw "Publishing the installer failed" }

Copy-Item (Join-Path $setupOut "ModalSetup.exe") (Join-Path $artifacts "ModalSetup.exe")
Remove-Item $payload
Remove-Item $setupOut -Recurse -Force

$setup = Get-Item (Join-Path $artifacts "ModalSetup.exe")
Step ("Done: {0} ({1:N1} MB)" -f $setup.FullName, ($setup.Length / 1MB))

# Linux gets the same build, as an AppImage (skipped, with a note, where WSL isn't available)
& (Join-Path $PSScriptRoot "build-appimage.ps1") -Configuration $Configuration
