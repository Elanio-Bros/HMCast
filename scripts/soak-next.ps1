<#
.SYNOPSIS
    Soak Test automatizado do ErsatzTV Next com biblioteca real.
.DESCRIPTION
    Executa monitoramento contínuo de longa duração (60 a 120 minutos) do canal Next em transmissão,
    verificando manifestos HLS, estabilidade de WorkingSet de memória (RAM) e ausência de erros no log.
#>

[CmdletBinding()]
param (
    [int]$DurationMinutes = 60,
    [int]$IntervalSeconds = 30,
    [string]$ChannelNumber = "1",
    [int]$Port = 8409,
    [string]$ConfigFolder = "$env:LOCALAPPDATA\ersatztv",
    [string]$ReportPath = "D:\Projetos\Video_TV\relatorios\SOAK_NEXT.md"
)

$ErrorActionPreference = "Stop"

Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "       HMCast 3.0 — Soak Test ErsatzTV Next (T12.22)       " -ForegroundColor Cyan
Write-Host "==========================================================" -ForegroundColor Cyan
Write-Host "Duração: $DurationMinutes minutos"
Write-Host "Intervalo de amostragem: $IntervalSeconds segundos"
Write-Host "Canal: $ChannelNumber"
Write-Host "Porta: $Port"
Write-Host "Pasta de Config: $ConfigFolder"
Write-Host "Relatório de Saída: $ReportPath"
Write-Host "=========================================================="

$baseUrl = "http://localhost:$Port"
$m3u8Url = "$baseUrl/iptv/channel/$ChannelNumber.m3u8"
$logFile = Join-Path $ConfigFolder "logs\ersatztv.log"

$results = [System.Collections.Generic.List[PSCustomObject]]::new()
$startTime = [System.DateTime]::Now
$endTime = $startTime.AddMinutes($DurationMinutes)
$baselineWorkingSetMb = 0.0
$maxWorkingSetMb = 0.0
$totalChecks = 0
$failedChecks = 0
$errorPatternsFound = [System.Collections.Generic.List[string]]::new()

# Inicia primeira requisição para acordar o canal Next se necessário
Write-Host "Iniciando sessão do canal $ChannelNumber..." -ForegroundColor Yellow
try {
    $firstReq = Invoke-WebRequest -Uri $m3u8Url -TimeoutSec 15 -UseBasicParsing
    Write-Host "Canal respondeu com status $($firstReq.StatusCode)" -ForegroundColor Green
} catch {
    Write-Host "Aviso: Primeira requisição retornou: $_" -ForegroundColor Yellow
}

Start-Sleep -Seconds 3

# Captura baseline de memória do processo ersatztv-channel
$nextProcesses = Get-Process -Name "ersatztv-channel" -ErrorAction SilentlyContinue
if ($nextProcesses) {
    $baselineWorkingSetMb = [math]::Round(($nextProcesses | Measure-Object -Property WorkingSet64 -Sum).Sum / 1MB, 2)
    Write-Host "Baseline WorkingSet (ersatztv-channel): $baselineWorkingSetMb MB" -ForegroundColor Green
} else {
    Write-Host "Aviso: Processo ersatztv-channel ainda não detectado no início." -ForegroundColor Yellow
}

$iteration = 0
while ([System.DateTime]::Now -lt $endTime) {
    $iteration++
    $now = [System.DateTime]::Now
    $elapsedMinutes = [math]::Round(($now - $startTime).TotalMinutes, 1)

    $statusOk = $true
    $detail = ""
    $extInfCount = 0

    # 1. Verifica manifesto M3U8
    try {
        $resp = Invoke-WebRequest -Uri $m3u8Url -TimeoutSec 10 -UseBasicParsing
        if ($resp.StatusCode -eq 200) {
            $content = if ($resp.Content -is [byte[]]) { [System.Text.Encoding]::UTF8.GetString($resp.Content) } else { $resp.Content.ToString() }
            
            # Se for Master Playlist, localiza a Media Playlist filha (ex: /iptv/session/1/live.m3u8)
            $mediaPlaylistUrl = $null
            if ($content -match "(http[^\r\n]+\.m3u8|live\.m3u8)") {
                $matchedUri = $Matches[1]
                if ($matchedUri.StartsWith("http")) {
                    $mediaPlaylistUrl = $matchedUri
                } else {
                    $mediaPlaylistUrl = "$baseUrl/iptv/session/$ChannelNumber/$matchedUri"
                }
            }

            if ($mediaPlaylistUrl) {
                $subResp = Invoke-WebRequest -Uri $mediaPlaylistUrl -TimeoutSec 10 -UseBasicParsing
                if ($subResp.StatusCode -eq 200) {
                    $content = if ($subResp.Content -is [byte[]]) { [System.Text.Encoding]::UTF8.GetString($subResp.Content) } else { $subResp.Content.ToString() }
                }
            }

            $extInfs = [regex]::Matches($content, "#EXTINF:([0-9\.]+)")
            $extInfCount = $extInfs.Count
            if ($extInfCount -eq 0) {
                $statusOk = $false
                $detail = "MANIFESTO_VAZIO (zero EXTINF)"
            } else {
                $detail = "$extInfCount segmentos ativos"
            }
        } else {
            $statusOk = $false
            $detail = "HTTP $($resp.StatusCode)"
        }
    } catch {
        $statusOk = $false
        $detail = "Falha HTTP: $($_.Exception.Message)"
    }

    # 2. Mede memória do ersatztv-channel
    $currentWorkingSetMb = 0.0
    $nextProcs = Get-Process -Name "ersatztv-channel" -ErrorAction SilentlyContinue
    if ($nextProcs) {
        $currentWorkingSetMb = [math]::Round(($nextProcs | Measure-Object -Property WorkingSet64 -Sum).Sum / 1MB, 2)
        if ($baselineWorkingSetMb -eq 0) {
            $baselineWorkingSetMb = $currentWorkingSetMb
        }
        if ($currentWorkingSetMb -gt $maxWorkingSetMb) {
            $maxWorkingSetMb = $currentWorkingSetMb
        }
        if ($baselineWorkingSetMb -gt 0 -and $currentWorkingSetMb -gt ($baselineWorkingSetMb * 2.0)) {
            $statusOk = $false
            $detail += " [ALERTA: WorkingSet $currentWorkingSetMb MB > 2x baseline]"
        }
    }

    # 3. Verifica logs recentes para palavras-chave proibidas
    if (Test-Path $logFile) {
        $recentLines = Get-Content $logFile -Tail 50 -ErrorAction SilentlyContinue
        foreach ($line in $recentLines) {
            if ($line -match "TRAVADO|unable to select|unrecognized schema|MANIFESTO_VAZIO") {
                $statusOk = $false
                $matched = $Matches[0]
                if (-not $errorPatternsFound.Contains($matched)) {
                    $errorPatternsFound.Add($matched)
                }
                $detail += " [Log: $matched]"
            }
        }
    }

    $totalChecks++
    if (-not $statusOk) {
        $failedChecks++
    }

    $statusText = if ($statusOk) { "OK" } else { "FALHA" }
    $statusColor = if ($statusOk) { "Green" } else { "Red" }

    $entry = [PSCustomObject]@{
        Timestamp        = $now.ToString("yyyy-MM-dd HH:mm:ss")
        ElapsedMin       = $elapsedMinutes
        Status           = $statusText
        Segments         = $extInfCount
        WorkingSetMb     = $currentWorkingSetMb
        Detail           = $detail
    }
    $results.Add($entry)

    Write-Host "[$($entry.Timestamp)] Min: $($entry.ElapsedMin) | Status: $($entry.Status) | RAM: $($entry.WorkingSetMb) MB | Detalhe: $($entry.Detail)" -ForegroundColor $statusColor

    Start-Sleep -Seconds $IntervalSeconds
}

Write-Host "`n=== Finalizando Soak Test ===" -ForegroundColor Cyan
Write-Host "Total de verificações: $totalChecks"
Write-Host "Falhas: $failedChecks"
Write-Host "Memória Máxima: $maxWorkingSetMb MB (Baseline: $baselineWorkingSetMb MB)"

# Gera relatório Markdown
$growthStr = if ($baselineWorkingSetMb -gt 0) { [math]::Round(($maxWorkingSetMb / $baselineWorkingSetMb), 2).ToString() + "x" } else { "N/A" }
$verdictStr = if ($failedChecks -eq 0) { "APROVADO [x]" } else { "REPROVADO [!]" }
$leakStr = if ($baselineWorkingSetMb -eq 0 -or $maxWorkingSetMb -lt ($baselineWorkingSetMb * 2.0)) { "PASSO (Estável)" } else { "FALHA (Crescimento excessivo)" }
$contStr = if ($failedChecks -eq 0) { "PASSO (100% dos manifestos continham EXTINF > 0)" } else { "FALHA ($failedChecks falhas)" }
$errStr = if ($errorPatternsFound.Count -eq 0) { "Zero ocorrências de TRAVADO, unable to select, unrecognized schema ou MANIFESTO_VAZIO" } else { "Erros encontrados: " + ($errorPatternsFound -join ", ") }

$md = @"
# Relatório de Soak Test do ErsatzTV Next (T12.22 / Critério 12 do G6)

**Data de Início:** $($startTime.ToString("yyyy-MM-dd HH:mm:ss"))  
**Data de Término:** $([System.DateTime]::Now.ToString("yyyy-MM-dd HH:mm:ss"))  
**Duração Programada:** $DurationMinutes minutos  
**Canal Monitorado:** Canal $ChannelNumber  
**Baseline WorkingSet Inicial:** $baselineWorkingSetMb MB  
**Pico Máximo de WorkingSet:** $maxWorkingSetMb MB  
**Taxa de Crescimento de Memória:** $growthStr  
**Total de Amostras:** $totalChecks  
**Falhas Detectadas:** $failedChecks  
**Veredito:** $verdictStr

---

## 1. Resumo de Estabilidade e Recursos

- **Vazamento de Memória (< 2x baseline):** $leakStr
- **Continuidade do Manifesto HLS:** $contStr
- **Erros no Log:** $errStr

---

## 2. Tabela de Amostras Coletadas

| Horário | Tempo Decorrido (min) | Status | Segmentos | WorkingSet (MB) | Detalhe |
| :--- | :--- | :--- | :--- | :--- | :--- |
"@

foreach ($r in $results) {
    $md += "`n| $($r.Timestamp) | $($r.ElapsedMin) | $($r.Status) | $($r.Segments) | $($r.WorkingSetMb) | $($r.Detail) |"
}

[System.IO.File]::WriteAllText($ReportPath, $md)
Write-Host "Relatório salvo em $ReportPath" -ForegroundColor Green

if ($failedChecks -gt 0) {
    exit 1
} else {
    exit 0
}
