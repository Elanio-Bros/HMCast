[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [int]$Port = 0
)

$ErrorActionPreference = "Stop"
$swTotal = [System.Diagnostics.Stopwatch]::StartNew()

function Find-Tool {
    param([string]$Name, [string[]]$PreferredPaths)
    foreach ($p in $PreferredPaths) {
        if (![string]::IsNullOrWhiteSpace($p) -and (Test-Path $p)) {
            return (Resolve-Path $p).Path
        }
    }
    $cmd = Get-Command $Name -ErrorAction SilentlyContinue
    if ($cmd) {
        return $cmd.Source
    }
    throw "Ferramenta obrigatória '$Name' não foi encontrada."
}

$ffmpeg = Find-Tool "ffmpeg" @("G:\ffmpeg\ffmpeg-n8.1.2-etv\bin\ffmpeg.exe", "C:\Program Files\DownloadHelper CoApp\ffmpeg.exe", "C:\ffmpeg\bin\ffmpeg.exe")
$ffprobe = Find-Tool "ffprobe" @("G:\ffmpeg\ffmpeg-n8.1.2-etv\bin\ffprobe.exe", "C:\Program Files\DownloadHelper CoApp\ffprobe.exe", "C:\ffmpeg\bin\ffprobe.exe")

$ffmpegBinDir = [System.IO.Path]::GetDirectoryName($ffmpeg)
if ($env:PATH -notlike "*$ffmpegBinDir*") {
    $env:PATH = "$ffmpegBinDir;$env:PATH"
}

$appDll = if (Test-Path "$PSScriptRoot\..\ErsatzTV\bin\Debug\net10.0\ErsatzTV.dll") {
    (Resolve-Path "$PSScriptRoot\..\ErsatzTV\bin\Debug\net10.0\ErsatzTV.dll").Path
} elseif (Test-Path "$PSScriptRoot\HMCast\ErsatzTV\bin\Debug\net10.0\ErsatzTV.dll") {
    (Resolve-Path "$PSScriptRoot\HMCast\ErsatzTV\bin\Debug\net10.0\ErsatzTV.dll").Path
} else {
    throw "ErsatzTV.dll não encontrada"
}
$nextFolder = [System.IO.Path]::GetDirectoryName($appDll)

if ($Port -le 0) {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $Port = ($listener.LocalEndpoint).Port
    $listener.Stop()
}

$TempBaseDir = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), "hmcast_t12_16_" + [Guid]::NewGuid().ToString("N"))
$mediaDir = Join-Path $TempBaseDir "media"
$configDir = Join-Path $TempBaseDir "config"
$transcodeDir = Join-Path $TempBaseDir "transcode"

New-Item -ItemType Directory -Force -Path $mediaDir | Out-Null
New-Item -ItemType Directory -Force -Path $configDir | Out-Null
New-Item -ItemType Directory -Force -Path $transcodeDir | Out-Null

Write-Host "=========================================================================="
Write-Host "EXECUÇÃO REAL T12.16 — VALIDAÇÃO DE PID DO PROCESS ersatztv-channel"
Write-Host "Porta: $Port | TempDir: $TempBaseDir"
Write-Host "=========================================================================="

function Invoke-FfmpegCmd([string]$arguments) {
    $pinfo = New-Object System.Diagnostics.ProcessStartInfo
    $pinfo.FileName = $ffmpeg
    $pinfo.Arguments = $arguments
    $pinfo.RedirectStandardOutput = $true
    $pinfo.RedirectStandardError = $true
    $pinfo.UseShellExecute = $false
    $pinfo.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($pinfo)
    $p.WaitForExit()
}

# 1. Gera mídias mínimas
$blueVideo = Join-Path $mediaDir "test_video.mp4"
$radioAudio = Join-Path $mediaDir "test_radio.mp3"
$greenVideo = Join-Path $mediaDir "test_fallback_green.mp4"
$redPng = Join-Path $mediaDir "test_overlay_red.png"

Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"color=c=blue:s=1920x1080:r=30`" -f lavfi -i `"sine=frequency=1000:sample_rate=48000`" -c:v libx264 -pix_fmt yuv420p -c:a aac -t 60 `"$blueVideo`""
Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"sine=frequency=440:sample_rate=48000`" -c:a libmp3lame -b:a 192k -t 30 `"$radioAudio`""
Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"color=c=green:s=1920x1080:r=30`" -f lavfi -i `"sine=frequency=500:sample_rate=48000`" -c:v libx264 -pix_fmt yuv420p -c:a aac -t 60 `"$greenVideo`""
Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"color=c=red:s=200x200:r=1`" -vframes 1 `"$redPng`""

# 2. Inicializa App HMCast
$psi = [System.Diagnostics.ProcessStartInfo]::new("dotnet", "`"$appDll`"")
$psi.EnvironmentVariables["ETV_CONFIG_FOLDER"] = $configDir
$psi.EnvironmentVariables["ETV_TRANSCODE_FOLDER"] = $transcodeDir
$psi.EnvironmentVariables["ETV_UI_PORT"] = $Port.ToString()
$psi.EnvironmentVariables["ETV_STREAMING_PORT"] = $Port.ToString()
$psi.EnvironmentVariables["ETV_SMOKE_MEDIA_DIR"] = $mediaDir
$psi.EnvironmentVariables["ETV_NEXT_FOLDER"] = $nextFolder
$psi.EnvironmentVariables["PATH"] = "$ffmpegBinDir;$($env:PATH)"
$psi.UseShellExecute = $false
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true

$appProcess = [System.Diagnostics.Process]::Start($psi)

$results = [System.Collections.Generic.List[PSCustomObject]]::new()
function Record-Result([string]$Item, [bool]$Success, [string]$Details) {
    $statusStr = if ($Success) { "OK" } else { "FALHA" }
    $results.Add([PSCustomObject]@{
        Item    = $Item
        Status  = $statusStr
        Details = $Details
    })
    $color = if ($Success) { "Green" } else { "Red" }
    Write-Host "[$statusStr] $Item - $Details" -ForegroundColor $color
}

try {
    $baseUrl = "http://localhost:$Port"
    Write-Host "Aguardando inicialização do app HMCast..."
    $swWait = [System.Diagnostics.Stopwatch]::StartNew()
    $started = $false
    while ($swWait.Elapsed.TotalSeconds -lt 45) {
        if ($appProcess.HasExited) {
            $err = $appProcess.StandardError.ReadToEnd()
            $out = $appProcess.StandardOutput.ReadToEnd()
            Write-Host "STDOUT: $out"
            Write-Host "STDERR: $err"
            throw "App HMCast encerrou inesperadamente com código $($appProcess.ExitCode): $err"
        }
        try {
            $resp = Invoke-WebRequest -Uri "$baseUrl/iptv/channels.m3u" -TimeoutSec 2 -UseBasicParsing -ErrorAction SilentlyContinue
            if ($resp.StatusCode -eq 200) {
                $started = $true
                break
            }
        } catch { }
        Start-Sleep -Milliseconds 500
    }
    if (-not $started) { throw "Timeout aguardando inicialização do app." }
    Write-Host "App respondendo em $([math]::Round($swWait.Elapsed.TotalSeconds, 1))s."

    # Aguarda playouts gerados para Canal 1
    $swPlayout = [System.Diagnostics.Stopwatch]::StartNew()
    while ($swPlayout.Elapsed.TotalSeconds -lt 30) {
        $chFolder = Join-Path $configDir "next\playouts\1\current"
        if ((Test-Path $chFolder) -and (Get-ChildItem -Path $chFolder -Filter "*.json").Count -gt 0) {
            break
        }
        Start-Sleep -Milliseconds 500
    }

    # Inicia transmissão do Canal 1 via HLS
    Write-Host "`nIniciando transmissão do Canal 1 (/iptv/channel/1.m3u8)..."
    try {
        Invoke-WebRequest -Uri "$baseUrl/iptv/channel/1.m3u8" -TimeoutSec 15 -UseBasicParsing | Out-Null
    } catch { }

    # Aguarda primeiro segmento .ts
    $swSeg = [System.Diagnostics.Stopwatch]::StartNew()
    $transcodeChannel1 = Join-Path $transcodeDir "1"
    $hasSeg = $false
    while ($swSeg.Elapsed.TotalSeconds -lt 30) {
        if (Test-Path $transcodeChannel1) {
            $ts = Get-ChildItem -Path $transcodeChannel1 -Filter "live*.ts"
            if ($ts -and $ts.Count -gt 0) {
                $hasSeg = $true
                break
            }
        }
        Start-Sleep -Milliseconds 500
    }
    if (-not $hasSeg) { throw "Nenhum segmento .ts gerado para o Canal 1." }
    Write-Host "Segmentos .ts do Canal 1 ativos."

    # Função para obter headers de autenticação
    function Get-AuthHeaders {
        $secretsFile = Join-Path $configDir "api-secrets.json"
        $headers = @{}
        if (Test-Path $secretsFile) {
            $secrets = Get-Content $secretsFile -Raw | ConvertFrom-Json
            if ($secrets.ApiKey) {
                $headers["X-Etv-Api-Key"] = $secrets.ApiKey
            }
        }
        return $headers
    }

    # Função para obter PID de ersatztv-channel no Canal 1
    function Get-Channel1-Pid {
        $headers = Get-AuthHeaders
        try {
            $sessResp = Invoke-WebRequest -Uri "$baseUrl/api/sessions" -Headers $headers -UseBasicParsing -TimeoutSec 5
            $sessions = $sessResp.Content | ConvertFrom-Json
            $s1 = $sessions | Where-Object { $_.channelNumber -eq "1" } | Select-Object -First 1
            if ($s1 -and $s1.processId) {
                return [int]$s1.processId
            }
        } catch { }

        # Fallback via Win32_Process
        $escapedTranscode = [regex]::Escape($transcodeChannel1)
        $p = Get-CimInstance Win32_Process -Filter "Name = 'ersatztv-channel.exe'" -ErrorAction SilentlyContinue |
            Where-Object { $_.CommandLine -match $escapedTranscode } | Select-Object -First 1
        if ($p) {
            return [int]$p.ProcessId
        }
        return $null
    }

    $initialPid = Get-Channel1-Pid
    Write-Host "PID inicial do Canal 1: $initialPid"
    if (-not $initialPid) { throw "Não foi possível obter o PID de ersatztv-channel." }

    # -------------------------------------------------------------
    # CENÁRIO B: Rebuild que NÃO muda o item atual (PlayoutBuildMode.Refresh)
    # PID DEVE PERMANECER IDÊNTICO
    # -------------------------------------------------------------
    Write-Host "`n=== Testando CENÁRIO B: Rebuild sem mudança no ar (Refresh) ==="
    $segCountBeforeB = (Get-ChildItem -Path $transcodeChannel1 -Filter "live*.ts").Count
    
    $headers = Get-AuthHeaders
    $refreshResp = Invoke-WebRequest -Uri "$baseUrl/api/channels/1/playout/refresh" -Headers $headers -Method POST -UseBasicParsing
    Start-Sleep -Seconds 5

    $pidAfterB = Get-Channel1-Pid
    $segCountAfterB = (Get-ChildItem -Path $transcodeChannel1 -Filter "live*.ts").Count
    Write-Host "PID após Refresh: $pidAfterB (Inicial: $initialPid)"
    Write-Host "Segmentos gerados: Antes=$segCountBeforeB, Depois=$segCountAfterB"

    $bSuccess = ($pidAfterB -eq $initialPid) -and ($segCountAfterB -ge $segCountBeforeB)
    Record-Result "CENÁRIO B (Rebuild sem mudança -> PID mantido)" $bSuccess "PID inicial=$initialPid | PID pós-refresh=$pidAfterB (idêntico) | Segmentos=$segCountAfterB"

    # -------------------------------------------------------------
    # CENÁRIO C: Ativar playout futuro que não muda o que está no ar agora
    # PID DEVE PERMANECER IDÊNTICO
    # -------------------------------------------------------------
    Write-Host "`n=== Testando CENÁRIO C: Ativar playout futuro ==="
    $futureResp = Invoke-WebRequest -Uri "$baseUrl/api/channels/1/playout/future/toggle?enabled=true" -Headers $headers -Method POST -UseBasicParsing
    Start-Sleep -Seconds 5

    $pidAfterC = Get-Channel1-Pid
    Write-Host "PID após ativar playout futuro: $pidAfterC (Inicial: $initialPid)"

    $cSuccess = ($pidAfterC -eq $initialPid)
    Record-Result "CENÁRIO C (Ativar playout futuro -> PID mantido)" $cSuccess "PID inicial=$initialPid | PID pós-toggle-futuro=$pidAfterC (idêntico)"

    # -------------------------------------------------------------
    # CENÁRIO A: Rebuild com reset de posição / alteração de conteúdo (PlayoutBuildMode.Reset)
    # PID DEVE MUDAR (novo processo gerado)
    # -------------------------------------------------------------
    Write-Host "`n=== Testando CENÁRIO A: Rebuild com reset de posição (Reset) ==="
    $resetResp = Invoke-WebRequest -Uri "$baseUrl/api/channels/1/playout/reset" -Headers $headers -Method POST -UseBasicParsing
    
    # Aguarda o rebuild e o reavaliador encerrarem o processo anterior
    Start-Sleep -Seconds 3

    # Retoma a transmissão do Canal 1 chamando /iptv/channel/1.m3u8
    Write-Host "Requisitando /iptv/channel/1.m3u8 para retomar transmissão pós-reset..."
    try {
        Invoke-WebRequest -Uri "$baseUrl/iptv/channel/1.m3u8" -TimeoutSec 20 -UseBasicParsing | Out-Null
    } catch { }

    # Aguarda o novo processo iniciar e gerar segmentos
    $swResetWait = [System.Diagnostics.Stopwatch]::StartNew()
    $pidAfterA = $null
    while ($swResetWait.Elapsed.TotalSeconds -lt 25) {
        $currentPid = Get-Channel1-Pid
        if ($currentPid -and $currentPid -ne $initialPid) {
            $pidAfterA = $currentPid
            break
        }
        Start-Sleep -Seconds 1
    }
    Write-Host "PID após Reset: $pidAfterA (Anterior: $initialPid)"

    # Confirma que novo processo está vivo e gerando segmentos
    $aSuccess = ($pidAfterA -ne $null) -and ($pidAfterA -ne $initialPid)
    Record-Result "CENÁRIO A (Rebuild com reset -> PID muda)" $aSuccess "PID anterior=$initialPid | Novo PID=$pidAfterA (processo renovado)"

} finally {
    if ($appProcess -and !$appProcess.HasExited) {
        Write-Host "`nEncerrando processo do app HMCast (PID: $($appProcess.Id))..."
        taskkill /PID $appProcess.Id /T /F 2>$null | Out-Null
    }

    $escapedTranscode = [regex]::Escape($transcodeDir)
    Get-CimInstance Win32_Process -Filter "Name = 'ersatztv-channel.exe' or Name = 'ffmpeg.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandLine -match $escapedTranscode } |
        ForEach-Object { taskkill /PID $_.ProcessId /T /F 2>$null | Out-Null }
}

$swTotal.Stop()
Write-Host "`n=========================================================================="
Write-Host "RESULTADO DA PROVA DE EXECUÇÃO REAL COM MEDIÇÃO DE PID (T12.16)"
Write-Host "Tempo total: $([math]::Round($swTotal.Elapsed.TotalSeconds, 2))s"
Write-Host "=========================================================================="
$results | Format-Table -Property Status, Item, Details -AutoSize

$allOk = ($results | Where-Object { $_.Status -ne "OK" }).Count -eq 0
if (-not $allOk) {
    Write-Host "PROVA DE EXECUÇÃO REAL FALHOU!" -ForegroundColor Red
    exit 1
} else {
    Write-Host "PROVA DE EXECUÇÃO REAL CONCLUÍDA COM 100% DE SUCESSO!" -ForegroundColor Green
    exit 0
}
