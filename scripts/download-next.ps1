<#
.SYNOPSIS
    Downloads and installs the pinned ErsatzTV Next engine binary (ersatztv-channel.exe).

.DESCRIPTION
    Reads the pinned tag from .github/next-tag, downloads the release zip from
    ErsatzTV/next-develop-builds, extracts ersatztv-channel.exe into the destination
    folder (defaults to ErsatzTV/bin/Debug/net10.0), and verifies its version.

.PARAMETER Destination
    Target directory where ersatztv-channel.exe will be placed.
    Defaults to <repo-root>/ErsatzTV/bin/Debug/net10.0
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$Destination
)

$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $scriptDir "..")).Path

if ([string]::IsNullOrWhiteSpace($Destination)) {
    $Destination = Join-Path $repoRoot "ErsatzTV\bin\Debug\net10.0"
} elseif (-not [System.IO.Path]::IsPathRooted($Destination)) {
    $Destination = [System.IO.Path]::GetFullPath((Join-Path (Get-Location) $Destination))
}

$tagFile = Join-Path $repoRoot ".github\next-tag"
if (-not (Test-Path $tagFile)) {
    throw "Tag file not found at '$tagFile'"
}

$tag = (Get-Content -Path $tagFile -Raw).Trim()
if ([string]::IsNullOrWhiteSpace($tag)) {
    throw "Tag in '$tagFile' is empty"
}

$archiveName = "ersatztv-next-$tag-windows-x64.zip"
$url = "https://github.com/ErsatzTV/next-develop-builds/releases/download/$tag/$archiveName"

Write-Host "Downloading Next binary ($tag for windows-x64)..."
Write-Host "Source: $url"
Write-Host "Destination: $Destination"

if (-not (Test-Path $Destination)) {
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
}

$tempZip = Join-Path ([System.IO.Path]::GetTempPath()) "ersatztv-next-$tag-$([System.Guid]::NewGuid().ToString('N')).zip"

try {
    $curlCmd = Get-Command curl.exe -ErrorAction SilentlyContinue
    if ($curlCmd) {
        & curl.exe -L -f -sS -o $tempZip $url
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path $tempZip) -or (Get-Item $tempZip).Length -eq 0) {
            throw "curl.exe failed to download '$url' (exit code: $LASTEXITCODE)"
        }
    } else {
        [System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12
        $ProgressPreference = 'SilentlyContinue'
        Invoke-WebRequest -Uri $url -OutFile $tempZip -UseBasicParsing
    }

    Write-Host "Extracting ersatztv-channel.exe..."
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($tempZip)
    try {
        $entry = $zip.Entries | Where-Object { $_.Name -eq "ersatztv-channel.exe" } | Select-Object -First 1
        if ($null -eq $entry) {
            throw "ersatztv-channel.exe not found in archive '$archiveName'"
        }

        $targetExe = Join-Path $Destination "ersatztv-channel.exe"
        if (Test-Path $targetExe) {
            Remove-Item $targetExe -Force
        }

        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $targetExe, $true)
    } finally {
        $zip.Dispose()
    }

    Write-Host "Successfully installed ersatztv-channel.exe to $targetExe"
    Write-Host "Verified version:"
    & $targetExe --version
} finally {
    if (Test-Path $tempZip) {
        Remove-Item $tempZip -Force -ErrorAction SilentlyContinue
    }
}
