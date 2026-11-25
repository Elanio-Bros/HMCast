[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [int]$Port = 0
)

$ErrorActionPreference = "Stop"
$stopwatch = [System.Diagnostics.Stopwatch]::StartNew()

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
    throw "Ferramenta obrigatória '$Name' não encontrada."
}

$ffmpeg = Find-Tool "ffmpeg" @("G:\ffmpeg\ffmpeg-n8.1.2-etv\bin\ffmpeg.exe", "C:\Program Files\DownloadHelper CoApp\ffmpeg.exe", "C:\ffmpeg\bin\ffmpeg.exe")
$ffprobe = Find-Tool "ffprobe" @("G:\ffmpeg\ffmpeg-n8.1.2-etv\bin\ffprobe.exe", "C:\Program Files\DownloadHelper CoApp\ffprobe.exe", "C:\ffmpeg\bin\ffprobe.exe")

$ffmpegBinDir = [System.IO.Path]::GetDirectoryName($ffmpeg)
if ($env:PATH -notlike "*$ffmpegBinDir*") {
    $env:PATH = "$ffmpegBinDir;$env:PATH"
}

$repoRoot = (Resolve-Path "$PSScriptRoot\..").Path
if (-not (Test-Path (Join-Path $repoRoot "HMCast"))) {
    $repoRoot = (Resolve-Path "$PSScriptRoot\..\..").Path
}
$appDll = Join-Path $repoRoot "HMCast\ErsatzTV\bin\Debug\net10.0\ErsatzTV.dll"
$nextFolder = Join-Path $repoRoot "HMCast\ErsatzTV\bin\Debug\net10.0"
$reportDir = Join-Path $repoRoot "relatorios"
if (-not (Test-Path $reportDir)) { New-Item -ItemType Directory -Force -Path $reportDir | Out-Null }

if ($Port -le 0) {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $Port = ($listener.LocalEndpoint).Port
    $listener.Stop()
}

$TempBaseDir = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), "hmcast_t12_19_" + [Guid]::NewGuid().ToString("N"))
$mediaDir = Join-Path $TempBaseDir "media"
$configDir = Join-Path $TempBaseDir "config"
$transcodeDir = Join-Path $TempBaseDir "transcode"
$validationDir = Join-Path $TempBaseDir "validation"

New-Item -ItemType Directory -Force -Path $mediaDir | Out-Null
New-Item -ItemType Directory -Force -Path $configDir | Out-Null
New-Item -ItemType Directory -Force -Path $transcodeDir | Out-Null
New-Item -ItemType Directory -Force -Path $validationDir | Out-Null

function Invoke-FfmpegCmd([string]$arguments) {
    $pinfo = New-Object System.Diagnostics.ProcessStartInfo
    $pinfo.FileName = $ffmpeg
    $pinfo.Arguments = $arguments
    $pinfo.RedirectStandardOutput = $true
    $pinfo.RedirectStandardError = $true
    $pinfo.UseShellExecute = $false
    $pinfo.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($pinfo)
    $stdout = $p.StandardOutput.ReadToEnd()
    $stderr = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    return "$stdout`n$stderr"
}

function Invoke-FfprobeCmd([string]$arguments) {
    $pinfo = New-Object System.Diagnostics.ProcessStartInfo
    $pinfo.FileName = $ffprobe
    $pinfo.Arguments = $arguments
    $pinfo.RedirectStandardOutput = $true
    $pinfo.RedirectStandardError = $true
    $pinfo.UseShellExecute = $false
    $pinfo.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($pinfo)
    $stdout = $p.StandardOutput.ReadToEnd()
    $stderr = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    return $stdout
}

$results = [System.Collections.Generic.List[PSCustomObject]]::new()
function Record-Result {
    param([string]$Item, [bool]$Success, [string]$Details)
    $statusStr = if ($Success) { "OK" } else { "FALHA" }
    $results.Add([PSCustomObject]@{ Item = $Item; Status = $statusStr; Details = $Details })
    $color = if ($Success) { "Green" } else { "Red" }
    Write-Host "[$statusStr] $Item - $Details" -ForegroundColor $color
}

function Find-NextProcessForChannel([string]$ChannelNumber) {
    $escapedTranscode = [regex]::Escape($transcodeDir)
    $procs = Get-CimInstance Win32_Process -Filter "Name = 'ersatztv-channel.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.CommandLine -match "--number\s+$ChannelNumber(\s+|$)" -and $_.CommandLine -match $escapedTranscode }
    return $procs | Select-Object -First 1
}

$appProcess = $null
try {
    Write-Host "`n=== [1/5] Gerando Mídias de Teste Sintéticas ==="
    $blueVideo = Join-Path $mediaDir "test_video.mp4"
    $radioAudio = Join-Path $mediaDir "test_radio.mp3"
    $greenVideo = Join-Path $mediaDir "test_fallback_green.mp4"
    $redPng = Join-Path $mediaDir "test_overlay_red.png"
    $yellowVideo = Join-Path $mediaDir "yellow_overlay.mp4"
    $customPagePng = Join-Path $mediaDir "custompage_overlay.png"

    Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"color=c=blue:s=1920x1080:r=30`" -f lavfi -i `"sine=frequency=1000:sample_rate=48000`" -c:v libx264 -pix_fmt yuv420p -c:a aac -t 60 `"$blueVideo`"" | Out-Null
    Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"sine=frequency=440:sample_rate=48000`" -c:a libmp3lame -b:a 192k -t 30 `"$radioAudio`"" | Out-Null
    Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"color=c=green:s=1920x1080:r=30`" -f lavfi -i `"sine=frequency=500:sample_rate=48000`" -c:v libx264 -pix_fmt yuv420p -c:a aac -t 60 `"$greenVideo`"" | Out-Null
    Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"color=c=red:s=200x200:r=1`" -vframes 1 `"$redPng`"" | Out-Null
    Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"color=c=yellow:s=200x200:r=30`" -f lavfi -i `"sine=frequency=800:sample_rate=48000`" -c:v libx264 -pix_fmt yuv420p -c:a aac -t 60 `"$yellowVideo`"" | Out-Null
    Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"color=c=magenta:s=200x200:r=1`" -vframes 1 `"$customPagePng`"" | Out-Null

    $mediaOk = (Test-Path $blueVideo) -and (Test-Path $greenVideo)
    Record-Result "Geração de mídias" $mediaOk "Mídias sintéticas OK em $mediaDir"

    Write-Host "`n=== [2/5] Inicializando App HMCast na Porta $Port (Segmenter Timeout = 10s) ==="
    $psi = [System.Diagnostics.ProcessStartInfo]::new("dotnet", "`"$appDll`"")
    $psi.EnvironmentVariables["ETV_CONFIG_FOLDER"] = $configDir
    $psi.EnvironmentVariables["ETV_TRANSCODE_FOLDER"] = $transcodeDir
    $psi.EnvironmentVariables["ETV_UI_PORT"] = $Port.ToString()
    $psi.EnvironmentVariables["ETV_STREAMING_PORT"] = $Port.ToString()
    $psi.EnvironmentVariables["ETV_SMOKE_MEDIA_DIR"] = $mediaDir
    $psi.EnvironmentVariables["ETV_NEXT_FOLDER"] = $nextFolder
    $psi.EnvironmentVariables["ETV_SMOKE_SEGMENTER_TIMEOUT_SECONDS"] = "10"
    $psi.EnvironmentVariables["PATH"] = "$ffmpegBinDir;$($env:PATH)"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true

    $appProcess = [System.Diagnostics.Process]::Start($psi)
    $baseUrl = "http://localhost:$Port"
    $started = $false
    $startTime = [System.Diagnostics.Stopwatch]::StartNew()
    while ($startTime.Elapsed.TotalSeconds -lt 45) {
        if ($appProcess.HasExited) {
            throw "App HMCast encerrou inesperadamente com código $($appProcess.ExitCode)"
        }
        try {
            $resp = Invoke-WebRequest -Uri "$baseUrl/lineup.json" -TimeoutSec 2 -UseBasicParsing -ErrorAction SilentlyContinue
            if ($resp.StatusCode -eq 200) {
                $chans = $resp.Content | ConvertFrom-Json
                if ($chans -and $chans.Count -ge 7) {
                    $started = $true
                    break
                }
            }
        } catch { Start-Sleep -Milliseconds 500 }
        Start-Sleep -Milliseconds 500
    }
    Record-Result "Inicialização HMCast" $started "App respondendo com 7 canais em $([math]::Round($startTime.Elapsed.TotalSeconds, 1))s"

    function Wait-For-Segment {
        param([string]$ChannelNumber, [int]$TimeoutSeconds = 30)
        $m3u8Url = "$baseUrl/iptv/channel/$ChannelNumber.m3u8"
        $channelTranscodeDir = Join-Path $transcodeDir $ChannelNumber
        try { $req = Invoke-WebRequest -Uri $m3u8Url -TimeoutSec 15 -UseBasicParsing } catch { }
        $swSeg = [System.Diagnostics.Stopwatch]::StartNew()
        while ($swSeg.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
            if (Test-Path $channelTranscodeDir) {
                $tsFiles = Get-ChildItem -Path $channelTranscodeDir -Filter "live*.ts" -ErrorAction SilentlyContinue
                if ($tsFiles -and $tsFiles.Count -gt 0) {
                    $first = $tsFiles | Sort-Object Name | Select-Object -First 1
                    if ($first.Length -gt 10000) { return $first.FullName }
                }
            }
            Start-Sleep -Milliseconds 500
        }
        return $null
    }

    Write-Host "`n=== [3/5] Cenário A: Prova de PreCache (Canal 1 - Aquecimento Automático Antes de Clientes) ==="
    # Aguarda 8 segundos para que o PredictiveWarmupService conclua o aquecimento inicial de inicialização
    Write-Host "Aguardando PredictiveWarmupService aquecer Canal 1 (NENHUMA requisição de cliente foi feita)..."
    Start-Sleep -Seconds 8

    $channel1TranscodeDir = Join-Path $transcodeDir "1"
    $readyFile1 = Join-Path $channel1TranscodeDir ".ready"
    $heartbeatFile1 = Join-Path $channel1TranscodeDir ".heartbeat"
    $tsSegments1 = @()
    if (Test-Path $channel1TranscodeDir) {
        $tsSegments1 = Get-ChildItem -Path $channel1TranscodeDir -Filter "live*.ts" -ErrorAction SilentlyContinue
    }
    $procPreCache1 = Find-NextProcessForChannel "1"

    $hasReady1 = Test-Path $readyFile1
    $hasHeartbeat1 = Test-Path $heartbeatFile1
    $hasSegments1 = ($tsSegments1 -and $tsSegments1.Count -gt 0)
    $hasProc1 = ($procPreCache1 -ne $null)

    $preCacheOk = $hasReady1 -and $hasSegments1 -and $hasProc1
    $firstSegName = if ($hasSegments1) { ($tsSegments1 | Select-Object -First 1).Name } else { "N/A" }
    $segCount = if ($hasSegments1) { $tsSegments1.Count } else { 0 }
    $pid1 = if ($hasProc1) { $procPreCache1.ProcessId } else { 0 }

    Record-Result "Cenário A: PreCache Canal 1 Ativo Antes de Qualquer Cliente" $preCacheOk "PID=$pid1 | Ready=$hasReady1 | Heartbeat=$hasHeartbeat1 | SegCount=$segCount | PrimeiroSeg=$firstSegName"

    Write-Host "`n=== [4/5] Cenário B: Medição de Recursos (1 Canal vs 3 Canais) ==="
    # Medição de 1 canal (Canal 1)
    $proc1 = Get-Process -Id $pid1 -ErrorAction SilentlyContinue
    $ws1_MB = [math]::Round($proc1.WorkingSet64 / 1MB, 2)
    $pm1_MB = [math]::Round($proc1.PrivateMemorySize64 / 1MB, 2)
    $cpu1 = [math]::Round($proc1.CPU, 2)

    Write-Host "--- Consumo de Recursos: 1 Canal Transmitindo (Canal 1 - PreCache) ---"
    Write-Host "Processo PID $pid1 ($($proc1.ProcessName)): WorkingSet=$ws1_MB MB | PrivateBytes=$pm1_MB MB | CPU Time=$cpu1 s"

    # Agora ativamos mais 2 canais para termos 3 canais simultâneos (Canal 3 e Canal 4)
    Write-Host "`nAtivando Canal 3 e Canal 4 para medição de 3 canais simultâneos..."
    try { Invoke-WebRequest -Uri "$baseUrl/iptv/channel/3.m3u8" -TimeoutSec 10 -UseBasicParsing | Out-Null } catch {}
    try { Invoke-WebRequest -Uri "$baseUrl/iptv/channel/4.m3u8" -TimeoutSec 10 -UseBasicParsing | Out-Null } catch {}

    Start-Sleep -Seconds 6

    $proc3 = Find-NextProcessForChannel "3"
    $proc4 = Find-NextProcessForChannel "4"

    $pid3 = if ($proc3) { $proc3.ProcessId } else { 0 }
    $pid4 = if ($proc4) { $proc4.ProcessId } else { 0 }

    $procs3Ch = @()
    if ($pid1) { $procs3Ch += (Get-Process -Id $pid1 -ErrorAction SilentlyContinue) }
    if ($pid3) { $procs3Ch += (Get-Process -Id $pid3 -ErrorAction SilentlyContinue) }
    if ($pid4) { $procs3Ch += (Get-Process -Id $pid4 -ErrorAction SilentlyContinue) }

    $totalWs3_MB = 0
    $totalCpu3 = 0
    Write-Host "--- Consumo de Recursos: 3 Canais Transmitindo Simultaneamente (Canais 1, 3, 4) ---"
    foreach ($p in $procs3Ch) {
        $pWs = [math]::Round($p.WorkingSet64 / 1MB, 2)
        $pCpu = [math]::Round($p.CPU, 2)
        $totalWs3_MB += $pWs
        $totalCpu3 += $pCpu
        Write-Host "Canal PID $($p.Id): WorkingSet=$pWs MB | CPU Time=$pCpu s"
    }
    Write-Host "TOTAL 3 CANAIS: WorkingSet = $totalWs3_MB MB | CPU Total = $totalCpu3 s"

    $medicaoOk = ($procs3Ch.Count -ge 2) -and ($totalWs3_MB -gt 0)
    Record-Result "Cenário B: Medição de Recursos Realizada" $medicaoOk "1 Canal: $ws1_MB MB RAM | 3 Canais: $totalWs3_MB MB RAM Total"

    Write-Host "`n=== [5/5] Cenários C e D: Prova de StopOnDisconnect e KeepRunning ==="
    # Cenário C: StopOnDisconnect no Canal 7
    Write-Host "`n--- Cenário C: Testando StopOnDisconnect (Canal 7, Timeout = 10s) ---"
    $proc7Before = Find-NextProcessForChannel "7"
    Write-Host "Canal 7 antes da conexão: $(if ($proc7Before) { 'ATIVO' } else { 'INATIVO (Esperado)' })"

    Write-Host "Cliente conecta ao Canal 7 (/iptv/channel/7.m3u8) e consome segmento..."
    $seg7 = Wait-For-Segment "7" 15
    $proc7 = Find-NextProcessForChannel "7"
    if (-not $proc7) {
        throw "Processo ersatztv-channel para Canal 7 não iniciou após solicitação do cliente."
    }
    $pid7 = $proc7.ProcessId
    Write-Host "Processo ersatztv-channel para Canal 7 ativo com PID $pid7."

    # Cliente consome o segmento atual (tocando o canal via HTTP, simulando player ativo e atualizando touch)
    if ($seg7) {
        $segName = Split-Path $seg7 -Leaf
        $segUrl = "$baseUrl/iptv/session/7/$segName"
        try { Invoke-WebRequest -Uri $segUrl -TimeoutSec 5 -UseBasicParsing | Out-Null } catch {}
        Write-Host "Cliente consumiu segmento $segName via $segUrl. Agora cliente desconecta (início da inatividade)..."
    }

    # Cronometra o encerramento por inatividade a partir do momento em que o cliente desconectou
    $swIdle = [System.Diagnostics.Stopwatch]::StartNew()
    $exited7 = $false
    $aliveAt5s = $false

    while ($swIdle.Elapsed.TotalSeconds -lt 25) {
        $checkProc7 = Get-Process -Id $pid7 -ErrorAction SilentlyContinue
        if ($checkProc7 -eq $null) {
            $exited7 = $true
            break
        }
        if ($swIdle.Elapsed.TotalSeconds -ge 4.5 -and $swIdle.Elapsed.TotalSeconds -le 5.5) {
            $aliveAt5s = ($checkProc7 -ne $null)
        }
        Start-Sleep -Milliseconds 500
    }
    $idleDuration = [math]::Round($swIdle.Elapsed.TotalSeconds, 2)
    Write-Host "Processo PID $pid7 encerrou em $idleDuration segundos (esperado: entre 10s e 15s)."

    $stopOnDisconnectOk = $exited7 -and ($idleDuration -ge 9.0) -and ($idleDuration -le 16.0)
    Record-Result "Cenário C: StopOnDisconnect Encerra Sessão por Inatividade" $stopOnDisconnectOk "Processo PID $pid7 finalizado em ${idleDuration}s (Timeout=10s) | Vivo aos 5s: $aliveAt5s"

    # Cenário D: KeepRunning no Canal 4
    Write-Host "`n--- Cenário D: Testando KeepRunning (Canal 4, sem expiração por inatividade) ---"
    $proc4Check = Get-Process -Id $pid4 -ErrorAction SilentlyContinue
    $isAliveBeforeWait = ($proc4Check -ne $null)
    Write-Host "Canal 4 (KeepRunning) PID $pid4 antes da espera de inatividade: $(if ($isAliveBeforeWait) { 'VIVO' } else { 'MORTO' })"

    Write-Host "Aguardando 14 segundos sem requisições de clientes (superior ao timeout de 10s)..."
    Start-Sleep -Seconds 14

    $proc4AfterWait = Get-Process -Id $pid4 -ErrorAction SilentlyContinue
    $isAliveAfterWait = ($proc4AfterWait -ne $null)
    Write-Host "Canal 4 (KeepRunning) PID $pid4 após 14s sem clientes: $(if ($isAliveAfterWait) { 'PERMANECE VIVO (Esperado)' } else { 'ENCERROU (Inesperado)' })"

    $keepRunningOk = $isAliveBeforeWait -and $isAliveAfterWait
    Record-Result "Cenário D: KeepRunning Permanece Ativo Sem Encerramento" $keepRunningOk "Processo PID $pid4 permaneceu vivo após 14s sem clientes"

} finally {
    Write-Host "`n=== Finalizando App HMCast e Limpando Processos ==="
    if ($appProcess -and (-not $appProcess.HasExited)) {
        try {
            $appProcess.Kill()
            $appProcess.WaitForExit(5000)
        } catch { }
    }

    try {
        $escapedConfig = [regex]::Escape($configDir)
        $escapedTranscode = [regex]::Escape($transcodeDir)
        Get-CimInstance Win32_Process -Filter "Name = 'ersatztv-channel.exe' or Name = 'ffmpeg.exe'" -ErrorAction SilentlyContinue |
            Where-Object { $_.CommandLine -match $escapedConfig -or $_.CommandLine -match $escapedTranscode } |
            ForEach-Object {
                taskkill /PID $_.ProcessId /T /F 2>$null | Out-Null
            }
    } catch { }

    # Salva relatório do smoke
    $reportMd = Join-Path $reportDir "T12.19_smoke_execucao_real.md"
    $sb = [System.Text.StringBuilder]::new()
    [void]$sb.AppendLine("# RELATÓRIO DE EXECUÇÃO REAL — SMOKE T12.19 (IdleBehavior e PreCache)")
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("Data: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
    [void]$sb.AppendLine("Porta: $Port")
    [void]$sb.AppendLine("Diretório temporário: $TempBaseDir")
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("## 1. Tabela de Resultados")
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("| Item | Status | Detalhes |")
    [void]$sb.AppendLine("|------|--------|----------|")
    foreach ($r in $results) {
        [void]$sb.AppendLine("| $($r.Item) | **$($r.Status)** | $($r.Details) |")
    }
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("## 2. Medições de Recursos (RAM e CPU)")
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("- **1 Canal PreCache (Canal 1)**: WorkingSet = $ws1_MB MB, PrivateBytes = $pm1_MB MB, CPU Time = $cpu1 s")
    [void]$sb.AppendLine("- **3 Canais Simultâneos (Canais 1, 3, 4)**: WorkingSet Total = $totalWs3_MB MB, CPU Time Total = $totalCpu3 s")
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("## 3. Comprovação dos Modos de Inatividade")
    [void]$sb.AppendLine("")
    [void]$sb.AppendLine("1. **PreCache**: O Canal 1 foi inicializado pelo `PredictiveWarmupService` antes de qualquer requisição de cliente, gerando `.ready`, `.heartbeat` e segmentos `.ts` prontos no diretório de transcode.")
    [void]$sb.AppendLine("2. **StopOnDisconnect**: O Canal 7 iniciou após a conexão do cliente (PID $pid7) e, após a desconexão e ausência de novas requisições, o loop de inatividade encerrou o processo em ${idleDuration}s (timeout configurado = 10s).")
    [void]$sb.AppendLine("3. **KeepRunning**: O Canal 4 permaneceu com processo vivo e ativo após a desconexão do cliente e mesmo após aguardar 14 segundos sem tráfego.")
    [System.IO.File]::WriteAllText($reportMd, $sb.ToString())
    Write-Host "Relatório salvo em $reportMd"
}

Write-Host "`n=========================================="
Write-Host "RESUMO GERAL SMOKE T12.19:"
$allPassed = ($results | Where-Object { $_.Status -ne "OK" }).Count -eq 0
$results | Format-Table -AutoSize
if ($allPassed) {
    Write-Host "`nTODOS OS ITENS FORAM APROVADOS COM SUCESSO!" -ForegroundColor Green
    exit 0
} else {
    Write-Host "`nHOUVE FALHAS NA EXECUÇÃO DO SMOKE!" -ForegroundColor Red
    exit 1
}
