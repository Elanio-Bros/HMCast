[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Position = 0)]
    [string]$DatabasePath = [System.IO.Path]::Combine($env:LOCALAPPDATA, 'ersatztv', 'ersatztv.sqlite3'),

    [switch]$Force
)

$fullPath = [System.IO.Path]::GetFullPath($DatabasePath)
Write-Host "Caminho do banco de dados: $fullPath"

if (-not (Test-Path $fullPath)) {
    Write-Warning "O arquivo de banco de dados não foi encontrado em: $fullPath"
    return
}

if (-not $Force) {
    $confirm = Read-Host "Tem certeza que deseja fazer backup e apagar o banco de dados HMCast? (S/N)"
    if ($confirm -notmatch '^[sSyY]') {
        Write-Host "Operação cancelada pelo usuário."
        return
    }
}

$dir = [System.IO.Path]::GetDirectoryName($fullPath)
$timestamp = (Get-Date).ToString("yyyyMMdd-HHmm")
$backupPath = [System.IO.Path]::Combine($dir, "ersatztv.sqlite3.bak-$timestamp")

if (Test-Path $backupPath) {
    $timestamp = (Get-Date).ToString("yyyyMMdd-HHmmss")
    $backupPath = [System.IO.Path]::Combine($dir, "ersatztv.sqlite3.bak-$timestamp")
}

Write-Host "Criando backup em: $backupPath"
Copy-Item -Path $fullPath -Destination $backupPath -Force

Write-Host "Apagando arquivo de banco de dados..."
Remove-Item -Path $fullPath -Force

$walPath = "$fullPath-wal"
if (Test-Path $walPath) {
    Remove-Item -Path $walPath -Force
}

$shmPath = "$fullPath-shm"
if (Test-Path $shmPath) {
    Remove-Item -Path $shmPath -Force
}

Write-Host "Banco de dados HMCast resetado com sucesso! Backup preservado em: $backupPath"
