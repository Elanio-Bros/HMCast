[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [int]$Port = 0,

    [Parameter(Position = 1)]
    [string]$TempBaseDir = "",

    [switch]$KeepRunning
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
    throw "Ferramenta obrigatória '$Name' não foi encontrada no PATH nem nos diretórios padrão."
}

$ffmpeg = Find-Tool "ffmpeg" @("G:\ffmpeg\ffmpeg-n8.1.2-etv\bin\ffmpeg.exe", "C:\Program Files\DownloadHelper CoApp\ffmpeg.exe", "C:\ffmpeg\bin\ffmpeg.exe")
$ffprobe = Find-Tool "ffprobe" @("G:\ffmpeg\ffmpeg-n8.1.2-etv\bin\ffprobe.exe", "C:\Program Files\DownloadHelper CoApp\ffprobe.exe", "C:\ffmpeg\bin\ffprobe.exe")

Write-Host "FFmpeg:  $ffmpeg"
Write-Host "FFprobe: $ffprobe"

# Garante ffmpeg no PATH do script e processos filhos
$ffmpegBinDir = [System.IO.Path]::GetDirectoryName($ffmpeg)
if ($env:PATH -notlike "*$ffmpegBinDir*") {
    $env:PATH = "$ffmpegBinDir;$env:PATH"
}

# Determina a raiz do repositório a partir de $PSScriptRoot
$repoRoot = $PSScriptRoot
if (Test-Path "$PSScriptRoot\HMCast\ErsatzTV\bin\Debug\net10.0\ErsatzTV.dll") {
    $repoRoot = $PSScriptRoot
} elseif (Test-Path "$PSScriptRoot\..\HMCast\ErsatzTV\bin\Debug\net10.0\ErsatzTV.dll") {
    $repoRoot = (Resolve-Path "$PSScriptRoot\..").Path
} elseif (Test-Path "$PSScriptRoot\..\..\HMCast\ErsatzTV\bin\Debug\net10.0\ErsatzTV.dll") {
    $repoRoot = (Resolve-Path "$PSScriptRoot\..\..").Path
}

$appDll = Join-Path $repoRoot "HMCast\ErsatzTV\bin\Debug\net10.0\ErsatzTV.dll"
$nextFolder = Join-Path $repoRoot "HMCast\ErsatzTV\bin\Debug\net10.0"
$reportDir = Join-Path $repoRoot "relatorios"

# Localiza porta livre se não fornecida
if ($Port -le 0) {
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $Port = ($listener.LocalEndpoint).Port
    $listener.Stop()
}
Write-Host "Porta selecionada: $Port"

# Configura pastas temporárias
if ([string]::IsNullOrWhiteSpace($TempBaseDir)) {
    $TempBaseDir = [System.IO.Path]::Combine([System.IO.Path]::GetTempPath(), "hmcast_smoke_" + [Guid]::NewGuid().ToString("N"))
}
$mediaDir = Join-Path $TempBaseDir "media"
$configDir = Join-Path $TempBaseDir "config"
$transcodeDir = Join-Path $TempBaseDir "transcode"
$validationDir = Join-Path $TempBaseDir "validation"

New-Item -ItemType Directory -Force -Path $mediaDir | Out-Null
New-Item -ItemType Directory -Force -Path $configDir | Out-Null
New-Item -ItemType Directory -Force -Path $transcodeDir | Out-Null
New-Item -ItemType Directory -Force -Path $validationDir | Out-Null

Write-Host "Diretório temporário de execução: $TempBaseDir"

$results = [System.Collections.Generic.List[PSCustomObject]]::new()

function Record-Result {
    param(
        [string]$Item,
        [bool]$Success,
        [string]$Details
    )
    $statusStr = if ($Success) { "OK" } else { "FALHA" }
    $results.Add([PSCustomObject]@{
        Item    = $Item
        Status  = $statusStr
        Details = $Details
    })
    $color = if ($Success) { "Green" } else { "Red" }
    Write-Host "[$statusStr] $Item - $Details" -ForegroundColor $color
}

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

$appProcess = $null
try {
    # ---------------------------------------------------------
    # 1. Geração de Mídia via lavfi
    # ---------------------------------------------------------
    Write-Host "`n=== [1/5] Gerando Mídias de Teste Sintéticas via FFmpeg ==="
    $blueVideo = Join-Path $mediaDir "test_video.mp4"
    $radioAudio = Join-Path $mediaDir "test_radio.mp3"
    $greenVideo = Join-Path $mediaDir "test_fallback_green.mp4"
    $redPng = Join-Path $mediaDir "test_overlay_red.png"

    # Vídeo azul 1080p 60s + áudio senoidal 1000 Hz
    Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"color=c=blue:s=1920x1080:r=30`" -f lavfi -i `"sine=frequency=1000:sample_rate=48000`" -c:v libx264 -pix_fmt yuv420p -c:a aac -t 60 `"$blueVideo`"" | Out-Null
    
    # Áudio senoidal 30s MP3 (440 Hz)
    Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"sine=frequency=440:sample_rate=48000`" -c:a libmp3lame -b:a 192k -t 30 `"$radioAudio`"" | Out-Null

    # Vídeo verde 1080p 60s para Fallback Slate + áudio senoidal 500 Hz
    Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"color=c=green:s=1920x1080:r=30`" -f lavfi -i `"sine=frequency=500:sample_rate=48000`" -c:v libx264 -pix_fmt yuv420p -c:a aac -t 60 `"$greenVideo`"" | Out-Null

    # PNG vermelho 200x200 com alfa
    Invoke-FfmpegCmd "-nostdin -loglevel error -y -f lavfi -i `"color=c=red:s=200x200:r=1`" -vframes 1 `"$redPng`"" | Out-Null

    $mediaFilesOk = (Test-Path $blueVideo) -and (Test-Path $radioAudio) -and (Test-Path $greenVideo) -and (Test-Path $redPng)
    Record-Result "Mídias de teste sintéticas (lavfi)" $mediaFilesOk "4 arquivos gerados em $mediaDir"

    # ---------------------------------------------------------
    # 2. Inicialização do App HMCast
    # ---------------------------------------------------------
    Write-Host "`n=== [2/5] Inicializando App HMCast na Porta $Port ==="
    if (-not (Test-Path $appDll)) {
        throw "Arquivo $appDll não encontrado. Compile o projeto antes de executar."
    }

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

    # Monitora startup e seed de canais
    $baseUrl = "http://localhost:$Port"
    $started = $false
    $startTime = [System.Diagnostics.Stopwatch]::StartNew()
    while ($startTime.Elapsed.TotalSeconds -lt 45) {
        if ($appProcess.HasExited) {
            $err = $appProcess.StandardError.ReadToEnd()
            throw "App HMCast encerrou inesperadamente com código $($appProcess.ExitCode): $err"
        }
        try {
            $resp = Invoke-WebRequest -Uri "$baseUrl/iptv/channels.m3u" -TimeoutSec 2 -UseBasicParsing -ErrorAction SilentlyContinue
            if ($resp.StatusCode -eq 200) {
                $lineupResp = Invoke-WebRequest -Uri "$baseUrl/lineup.json" -TimeoutSec 2 -UseBasicParsing -ErrorAction SilentlyContinue
                if ($lineupResp.StatusCode -eq 200) {
                    $chans = $lineupResp.Content | ConvertFrom-Json
                    if ($chans -and $chans.Count -ge 4) {
                        $started = $true
                        break
                    }
                }
            }
        }
        catch {
            Start-Sleep -Milliseconds 500
        }
        Start-Sleep -Milliseconds 500
    }

    Record-Result "Inicialização HMCast em banco limpo" $started "App respondendo na porta $Port e 4 canais cadastrados em $([math]::Round($startTime.Elapsed.TotalSeconds, 1))s"
    if ($started) {
        # Aguarda sincronização completa dos playouts dos 4 canais (evita condição de corrida no Next)
        Write-Host "Aguardando geração dos playouts JSON para os canais 1, 2, 3 e 4..."
        $swPlayout = [System.Diagnostics.Stopwatch]::StartNew()
        $playoutsReady = $false
        $missingChannels = @()
        while ($swPlayout.Elapsed.TotalSeconds -lt 30) {
            $allReady = $true
            $missingChannels = @()
            foreach ($ch in 1..4) {
                $chFolder = Join-Path $configDir "next\playouts\$ch\current"
                if (-not (Test-Path $chFolder)) {
                    $allReady = $false
                    $missingChannels += "Canal $ch (pasta ausente)"
                    continue
                }
                $jsonFiles = Get-ChildItem -Path $chFolder -Filter "*.json" -ErrorAction SilentlyContinue
                if (-not $jsonFiles -or $jsonFiles.Count -eq 0) {
                    $allReady = $false
                    $missingChannels += "Canal $ch (sem .json)"
                    continue
                }
            }
            if ($allReady) {
                $playoutsReady = $true
                break
            }
            Start-Sleep -Milliseconds 500
        }
        $missingDesc = if ($playoutsReady) { "" } else { " | Pendentes: " + ($missingChannels -join ", ") }
        Record-Result "Sincronização dos playouts Next (canais 1 a 4)" $playoutsReady "Arquivos JSON consolidados em $([math]::Round($swPlayout.Elapsed.TotalSeconds, 1))s$missingDesc"
    }

    # ---------------------------------------------------------
    # 3. Validação dos 4 Canais via /iptv/channel/{n}.m3u8
    # ---------------------------------------------------------
    Write-Host "`n=== [3/5] Validando Canais HLS (TV, Rádio, Fallback, ScreenLayout) ==="

    function Wait-For-Segment {
        param([string]$ChannelNumber, [int]$TimeoutSeconds = 30)
        $m3u8Url = "$baseUrl/iptv/channel/$ChannelNumber.m3u8"
        $channelTranscodeDir = Join-Path $transcodeDir $ChannelNumber
        
        # Faz a chamada HTTP para iniciar a sessão Next
        try {
            $req = Invoke-WebRequest -Uri $m3u8Url -TimeoutSec 15 -UseBasicParsing
        }
        catch { }

        $swSeg = [System.Diagnostics.Stopwatch]::StartNew()
        while ($swSeg.Elapsed.TotalSeconds -lt $TimeoutSeconds) {
            if (Test-Path $channelTranscodeDir) {
                $tsFiles = Get-ChildItem -Path $channelTranscodeDir -Filter "live*.ts" -ErrorAction SilentlyContinue
                if ($tsFiles -and $tsFiles.Count -gt 0) {
                    $first = $tsFiles | Sort-Object Name | Select-Object -First 1
                    if ($first.Length -gt 10000) {
                        return $first.FullName
                    }
                }
            }
            Start-Sleep -Milliseconds 500
        }
        return $null
    }

    Add-Type -AssemblyName System.Drawing

    # --- Canal 1: TV (Library + Loop) ---
    Write-Host "`n--- Canal 1: TV (Library + Loop) ---"
    $seg1 = Wait-For-Segment "1"
    if ($seg1) {
        $probeJson = Invoke-FfprobeCmd "-v error -show_entries stream=codec_name,codec_type,width,height -of json `"$seg1`"" | ConvertFrom-Json
        $vStream = $probeJson.streams | Where-Object { $_.codec_type -eq "video" } | Select-Object -First 1
        $aStream = $probeJson.streams | Where-Object { $_.codec_type -eq "audio" } | Select-Object -First 1
        $codecsOk = ($vStream -and $vStream.codec_name -eq "h264") -and ($aStream -and $aStream.codec_name -eq "aac")

        # Amostragem de cor: quadro central deve ser AZUL (B > 150, R < 60, G < 60)
        $frame1 = Join-Path $validationDir "frame_tv.png"
        Invoke-FfmpegCmd "-nostdin -loglevel error -y -i `"$seg1`" -vframes 1 `"$frame1`"" | Out-Null
        $bmp1 = [System.Drawing.Bitmap]::FromFile($frame1)
        $pTv = $bmp1.GetPixel([math]::Floor($bmp1.Width / 2), [math]::Floor($bmp1.Height / 2))
        $bmp1.Dispose()
        $isBlue = ($pTv.B -gt 150) -and ($pTv.R -lt 60) -and ($pTv.G -lt 60)

        # Validação de volume: tom senoidal de 1000 Hz NÃO deve ser silencioso (max_volume > -40 dB)
        $vol1Out = Invoke-FfmpegCmd "-nostdin -i `"$seg1`" -af volumedetect -vn -sn -dn -f null NUL"
        $vol1Match = [regex]::Match($vol1Out, "max_volume:\s*(-?[\d\.]+)\s*dB")
        $maxVol1 = if ($vol1Match.Success) { [double]::Parse($vol1Match.Groups[1].Value, [System.Globalization.CultureInfo]::InvariantCulture) } else { -99.0 }
        $hasSound1 = $maxVol1 -gt -40.0

        # Ausência de fallback.ass de erro
        $hasFallbackAss1 = Test-Path (Join-Path $transcodeDir "1\fallback.ass")

        $tvOk = $codecsOk -and $isBlue -and $hasSound1 -and (-not $hasFallbackAss1)
        Record-Result "Canal 1 (TV): H264 + AAC (Vídeo Azul + Tom 1000Hz)" $tvOk "Cor central B=$($pTv.B) R=$($pTv.R) G=$($pTv.G) | MaxVol=$maxVol1 dB | FallbackAss=$hasFallbackAss1"
    } else {
        Record-Result "Canal 1 (TV): H264 + AAC (Vídeo Azul + Tom 1000Hz)" $false "Timeout: nenhum segmento .ts gerado"
    }

    # --- Canal 2: Rádio (MP3 em Loop) ---
    Write-Host "`n--- Canal 2: Rádio (MP3 em Loop) ---"
    $seg2 = Wait-For-Segment "2"
    if ($seg2) {
        $probeJson = Invoke-FfprobeCmd "-v error -show_entries stream=codec_name,codec_type,width,height -of json `"$seg2`"" | ConvertFrom-Json
        $vStream = $probeJson.streams | Where-Object { $_.codec_type -eq "video" } | Select-Object -First 1
        $aStream = $probeJson.streams | Where-Object { $_.codec_type -eq "audio" } | Select-Object -First 1

        $frame2 = Join-Path $validationDir "frame_radio.png"
        Invoke-FfmpegCmd "-nostdin -loglevel error -y -i `"$seg2`" -vframes 1 `"$frame2`"" | Out-Null

        $bmp2 = [System.Drawing.Bitmap]::FromFile($frame2)
        $p1 = $bmp2.GetPixel([math]::Floor($bmp2.Width / 2), [math]::Floor($bmp2.Height / 2))
        $bmp2.Dispose()

        $isBlack = ($p1.R -lt 15) -and ($p1.G -lt 15) -and ($p1.B -lt 15)
        $isMinRes = ($vStream.width -le 640) -and ($vStream.height -le 360)

        # Validação de volume: tom de 440 Hz do MP3 NÃO deve ser silencioso (max_volume > -40 dB)
        $vol2Out = Invoke-FfmpegCmd "-nostdin -i `"$seg2`" -af volumedetect -vn -sn -dn -f null NUL"
        $vol2Match = [regex]::Match($vol2Out, "max_volume:\s*(-?[\d\.]+)\s*dB")
        $maxVol2 = if ($vol2Match.Success) { [double]::Parse($vol2Match.Groups[1].Value, [System.Globalization.CultureInfo]::InvariantCulture) } else { -99.0 }
        $hasSound2 = $maxVol2 -gt -40.0

        # Ausência de fallback.ass de erro
        $hasFallbackAss2 = Test-Path (Join-Path $transcodeDir "2\fallback.ass")

        $radioOk = ($vStream.codec_name -eq "h264") -and ($aStream.codec_name -eq "aac") -and $isBlack -and $isMinRes -and $hasSound2 -and (-not $hasFallbackAss2)
        Record-Result "Canal 2 (Rádio): Vídeo preto (res mínima) + AAC (Áudio 440Hz)" $radioOk "Pixel central R=$($p1.R) G=$($p1.G) B=$($p1.B) | Res=$($vStream.width)x$($vStream.height) | MaxVol=$maxVol2 dB | FallbackAss=$hasFallbackAss2"
    } else {
        Record-Result "Canal 2 (Rádio): Vídeo preto (res mínima) + AAC (Áudio 440Hz)" $false "Timeout: nenhum segmento .ts gerado"
    }

    # --- Canal 3: Fallback (playout vazio / lacuna, preenchido com vídeo verde) ---
    Write-Host "`n--- Canal 3: Fallback Slate (Coleção / Quadro Verde) ---"
    $seg3 = Wait-For-Segment "3"
    if ($seg3) {
        $frame3 = Join-Path $validationDir "frame_fallback.png"
        Invoke-FfmpegCmd "-nostdin -loglevel error -y -i `"$seg3`" -vframes 1 `"$frame3`"" | Out-Null

        $bmp3 = [System.Drawing.Bitmap]::FromFile($frame3)
        $pGreen = $bmp3.GetPixel([math]::Floor($bmp3.Width / 2), [math]::Floor($bmp3.Height / 2))
        $bmp3.Dispose()

        $isGreen = ($pGreen.G -gt 100) -and ($pGreen.R -lt 60) -and ($pGreen.B -lt 60)
        Record-Result "Canal 3 (Fallback): Quadro verde" $isGreen "Pixel central R=$($pGreen.R) G=$($pGreen.G) B=$($pGreen.B)"
    } else {
        Record-Result "Canal 3 (Fallback): Quadro verde" $false "Timeout: nenhum segmento .ts gerado"
    }

    # --- Canal 4: ScreenLayout (Overlay Imagem Vermelha e Texto) ---
    Write-Host "`n--- Canal 4: ScreenLayout (Overlay Vermelho + Texto) ---"
    $seg4 = Wait-For-Segment "4"
    if ($seg4) {
        $frame4 = Join-Path $validationDir "frame_screenlayout.png"
        Invoke-FfmpegCmd "-nostdin -loglevel error -y -i `"$seg4`" -vframes 1 `"$frame4`"" | Out-Null

        $bmp4 = [System.Drawing.Bitmap]::FromFile($frame4)

        # Região do overlay vermelho (posicionado em x=100, y=100, w=200, h=200) -> amostra em x=150, y=150
        $pOverlay = $bmp4.GetPixel(150, 150)
        $isRedInOverlay = ($pOverlay.R -gt 150) -and ($pOverlay.G -lt 60) -and ($pOverlay.B -lt 60)

        # Fora do overlay (canto direito x=1800, y=900) -> deve ser o azul original do vídeo
        $pOutside = $bmp4.GetPixel(1800, 900)
        $isBlueOutside = ($pOutside.B -gt 140) -and ($pOutside.R -lt 60)

        # Região do texto em x=500..800, y=100..160
        $textPixels = 0
        for ($x = 510; $x -lt 790; $x += 4) {
            for ($y = 110; $y -lt 150; $y += 2) {
                $pt = $bmp4.GetPixel($x, $y)
                if ($pt.R -gt 180 -and $pt.G -gt 180 -and $pt.B -gt 180) {
                    $textPixels++
                }
            }
        }
        $bmp4.Dispose()

        $slOk = $isRedInOverlay -and $isBlueOutside -and ($textPixels -gt 5)
        Record-Result "Canal 4 (ScreenLayout): Overlay vermelho e texto" $slOk "Overlay: R=$($pOverlay.R) G=$($pOverlay.G) B=$($pOverlay.B) | Fundo: R=$($pOutside.R) G=$($pOutside.G) B=$($pOutside.B) | Pixels texto=$textPixels"
    } else {
        Record-Result "Canal 4 (ScreenLayout): Overlay vermelho e texto" $false "Timeout: nenhum segmento .ts gerado"
    }

    # ---------------------------------------------------------
    # 4. Validação de Endpoints do Sistema
    # ---------------------------------------------------------
    Write-Host "`n=== [4/5] Validando Endpoints do Sistema ==="

    # GET /api/sessions (com X-Etv-Api-Key)
    try {
        $apiKey = ""
        $secretsFile = Join-Path $configDir "api-secrets.json"
        if (Test-Path $secretsFile) {
            $secrets = Get-Content $secretsFile -Raw | ConvertFrom-Json
            $apiKey = $secrets.ApiKey
        }
        $headers = @{}
        if (![string]::IsNullOrWhiteSpace($apiKey)) {
            $headers["X-Etv-Api-Key"] = $apiKey
        }

        $sessResp = Invoke-WebRequest -Uri "$baseUrl/api/sessions" -Headers $headers -UseBasicParsing -TimeoutSec 5
        $sessions = $sessResp.Content | ConvertFrom-Json
        $hasEngineNext = $false
        foreach ($s in $sessions) {
            if ($s.state -eq "next" -or $s.engine -eq "next") {
                $hasEngineNext = $true
                break
            }
        }
        Record-Result "Endpoint GET /api/sessions" $hasEngineNext "Sessões ativas: $($sessions.Count), Contém engine next: $hasEngineNext"
    } catch {
        Record-Result "Endpoint GET /api/sessions" $false "Exceção ao chamar endpoint: $($_.Exception.Message)"
    }

    # GET /iptv/channel/1.ts (devolve fluxo válido MPEG-TS)
    try {
        $probeTs = Invoke-FfprobeCmd "-v error -show_entries format=format_name -of default=noprint_wrappers=1:nokey=1 `"$baseUrl/iptv/channel/1.ts`""
        $isMpegTs = ($probeTs.Trim() -eq "mpegts")
        Record-Result "Endpoint GET /iptv/channel/1.ts (MPEG-TS)" $isMpegTs "Formato detectado via ffprobe: '$($probeTs.Trim())'"
    } catch {
        Record-Result "Endpoint GET /iptv/channel/1.ts (MPEG-TS)" $false "Exceção ao ler stream: $($_.Exception.Message)"
    }

    # GET /lineup.json (HDHomeRun lineup)
    try {
        $lineupResp = Invoke-WebRequest -Uri "$baseUrl/lineup.json" -UseBasicParsing -TimeoutSec 5
        $lineup = $lineupResp.Content | ConvertFrom-Json
        $hasChannels = ($lineup -and $lineup.Count -ge 4)
        Record-Result "Endpoint GET /lineup.json (HDHomeRun)" $hasChannels "Canais retornados: $($lineup.Count)"
    } catch {
        Record-Result "Endpoint GET /lineup.json (HDHomeRun)" $false "Exceção: $($_.Exception.Message)"
    }

    # GET /iptv/channels.m3u
    try {
        $m3uResp = Invoke-WebRequest -Uri "$baseUrl/iptv/channels.m3u" -UseBasicParsing -TimeoutSec 5
        $m3uContent = if ($m3uResp.Content -is [byte[]]) {
            [System.Text.Encoding]::UTF8.GetString($m3uResp.Content)
        } else {
            [string]$m3uResp.Content
        }
        $isM3u = $m3uContent.StartsWith("#EXTM3U") -and ($m3uContent.Contains("/iptv/channel/1.m3u8"))
        Record-Result "Endpoint GET /iptv/channels.m3u (M3U)" $isM3u "Retorna playlist com links válidos de canais"
    } catch {
        Record-Result "Endpoint GET /iptv/channels.m3u (M3U)" $false "Exceção: $($_.Exception.Message)"
    }

}
finally {
    if ($appProcess -and !$appProcess.HasExited -and !$KeepRunning) {
        Write-Host "`nEncerrando processo do app HMCast (PID: $($appProcess.Id))..."
        try {
            taskkill /PID $appProcess.Id /T /F 2>$null | Out-Null
        } catch { }
        try {
            Stop-Process -Id $appProcess.Id -Force -ErrorAction SilentlyContinue
        } catch { }
    }

    # Encerra qualquer processo filho ou órfão de ersatztv-channel ou ffmpeg deste diretório temporário
    try {
        $escapedConfig = [regex]::Escape($configDir)
        $escapedTranscode = [regex]::Escape($transcodeDir)
        Get-CimInstance Win32_Process -Filter "Name = 'ersatztv-channel.exe' or Name = 'ffmpeg.exe'" -ErrorAction SilentlyContinue |
            Where-Object { $_.CommandLine -match $escapedConfig -or $_.CommandLine -match $escapedTranscode } |
            ForEach-Object {
                taskkill /PID $_.ProcessId /T /F 2>$null | Out-Null
            }
    } catch { }
}

# ---------------------------------------------------------
# 5. Emissão da Tabela e Relatório
# ---------------------------------------------------------
$stopwatch.Stop()
$elapsedSec = [math]::Round($stopwatch.Elapsed.TotalSeconds, 2)

Write-Host "`n=========================================================================="
Write-Host "RESULTADO DO SMOKE TEST DO MOTOR NEXT (HMCast 3.0)"
Write-Host "Tempo total: $elapsedSec s"
Write-Host "=========================================================================="

$results | Format-Table -Property Status, Item, Details -AutoSize

$allPassed = ($results | Where-Object { $_.Status -ne "OK" }).Count -eq 0

# Salva resultado em relatorios/SMOKE_NEXT.md
if (-not (Test-Path $reportDir)) { New-Item -ItemType Directory -Force -Path $reportDir | Out-Null }
$reportFile = Join-Path $reportDir "SMOKE_NEXT.md"

$md = [System.Text.StringBuilder]::new()
[void]$md.AppendLine("# Relatório de Execução — Smoke Test Next Engine (T12.14)")
[void]$md.AppendLine("")
[void]$md.AppendLine("- **Data/Hora:** $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
[void]$md.AppendLine("- **Tempo Total:** $elapsedSec segundos")
[void]$md.AppendLine("- **Status Geral:** $(if ($allPassed) { 'APROVADO (100% OK)' } else { 'FALHA' })")
[void]$md.AppendLine("")
[void]$md.AppendLine("## Tabela de Resultados")
[void]$md.AppendLine("")
[void]$md.AppendLine("| Status | Item | Detalhes |")
[void]$md.AppendLine("|:------:|:-----|:---------|")
foreach ($r in $results) {
    [void]$md.AppendLine("| **$($r.Status)** | $($r.Item) | $($r.Details) |")
}
[void]$md.AppendLine("")
[void]$md.AppendLine("---")
[void]$md.AppendLine("*Gerado automaticamente por scripts/smoke-next.ps1*")

Set-Content -Path $reportFile -Value $md.ToString() -Encoding UTF8
Write-Host "Relatório salvo em: $reportFile"

if (-not $allPassed) {
    Write-Host "`nSMOKE TEST FALHOU! Pelo menos um item não passou." -ForegroundColor Red
    exit 1
} else {
    Write-Host "`nSMOKE TEST PASSOU COM SUCESSO! Todos os itens OK." -ForegroundColor Green
    exit 0
}
