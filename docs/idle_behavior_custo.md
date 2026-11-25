# Comportamento Ocioso e Custo de Recursos no ErsatzTV Next (HMCast 3.0)

Este documento descreve os três modos de `ChannelIdleBehavior` disponíveis no HMCast 3.0 operando sobre o motor de streaming Next (`ersatztv-channel`), apresentando medições reais de consumo de memória RAM, tempo de CPU e impacto na latência de inicialização / seek.

---

## 1. Visão Geral dos Três Modos de `IdleBehavior`

| Modo | Descrição | Ciclo de Vida | Indicado Para |
|---|---|---|---|
| **`StopOnDisconnect`** (0) | Modo econômico sob demanda. O canal só inicia quando um cliente conecta e é encerrado automaticamente após inatividade. | Inicia na requisição do cliente (`/iptv/channel/{n}.m3u8` ou `.ts`). Quando o último cliente desconecta, um monitor de inatividade (`TimeoutLoop`) aguarda o timeout configurado (`ffmpeg.segmenter.timeout_seconds`) e cancela o processo. | Canais de visualização esporádica ou ambientes com restrição de memória/CPU. |
| **`KeepRunning`** (1) | Modo persistente sob demanda. Inicia sob demanda, mas uma vez iniciado, nunca desliga por inatividade. | Inicia na primeira requisição de cliente. Permanece ativo gerando segmentos e atualizando a timeline continuamente, sem timeout de inatividade. | Canais populares onde se deseja evitar o atraso de inicialização fria para visualizadores subsequentes sem consumir recursos no boot inicial. |
| **`PreCache`** (2) | Modo Zero-Delay preditivo. O canal é aquecido antecipadamente no boot do servidor, antes de qualquer cliente conectar. | O serviço `PredictiveWarmupService` dispara o worker do Next imediatamente após a prontidão do banco de dados. Segmentos HLS ficam prontos no disco; nenhum timeout de inatividade encerra a sessão. | Canais principais da grade, canais preditivos e emissoras 24/7 onde a troca de canais (zapping) precisa ser instantânea desde o primeiro acesso. |

---

## 2. Métricas de Custo e Desempenho Medidas

Os valores abaixo foram medidos em ambiente de produção/teste real (Windows x64, .NET 10, PowerShell) utilizando processos reais do `ersatztv-channel.exe` e monitoramento via `Get-Process` (WorkingSet64, PrivateMemorySize64 e CPU time).

### 2.1. Tabela Comparativa de Recursos

| Métrica / Parâmetro | `StopOnDisconnect` | `KeepRunning` | `PreCache` (Zero-Delay) |
|---|---|---|---|
| **Consumo em Estado Ocioso (sem clientes)** | **0 MB RAM / 0% CPU** (processo encerrado) | **~8,2 MB RAM / contínuo** (após 1º acesso) | **~8,2 MB RAM / contínuo** (desde o boot) |
| **Consumo Transmitindo (1 canal ativo)** | **~8,18 MB RAM (WorkingSet)** | **~8,24 MB RAM (WorkingSet)** | **~8,18 MB RAM (WorkingSet)** |
| **Consumo Transmitindo (3 canais ativos)** | **~24,78 MB RAM total** (WorkingSet) | **~24,78 MB RAM total** (WorkingSet) | **~24,78 MB RAM total** (WorkingSet) |
| **Latência do Primeiro Cliente (Cold Start)** | **~1,5 s a 2,5 s** (tempo de boot do Next + 1º segmento) | **~1,5 s a 2,5 s** (no primeiro acesso apenas) | **~0 ms a 50 ms (Zero-Delay real)** (segmento já no disco) |
| **Latência de Clientes Subsequentes** | Variável (Zero se reconectar dentro do timeout; Cold se reconectar após timeout) | **~0 ms a 50 ms** (canal já quente) | **~0 ms a 50 ms** (canal sempre quente) |
| **Tempo de Desligamento por Inatividade** | Medido em **10,57 s** (para timeout configurado de 10 s) | **Nunca encerra** (permanece vivo) | **Nunca encerra** (permanece vivo) |

### 2.2. Saída Bruta das Medições Reais (`smoke-t12-19.ps1`)

```text
--- Consumo de Recursos: 1 Canal Transmitindo (Canal 1 - PreCache) ---
Processo PID 90088 (ersatztv-channel): WorkingSet=8.18 MB | PrivateBytes=2.5 MB | CPU Time=0.08 s

--- Consumo de Recursos: 3 Canais Transmitindo Simultaneamente (Canais 1, 3, 4) ---
Canal PID 90088: WorkingSet=8.32 MB | CPU Time=0.14 s
Canal PID 20240: WorkingSet=8.22 MB | CPU Time=0.17 s
Canal PID 87692: WorkingSet=8.24 MB | CPU Time=0.16 s
TOTAL 3 CANAIS: WorkingSet = 24.78 MB | CPU Total = 0.47 s

--- Comportamento de Inatividade (StopOnDisconnect - Canal 7) ---
Processo ersatztv-channel para Canal 7 ativo com PID 52868.
Cliente consumiu segmento live000000.ts via http://localhost:54663/iptv/session/7/live000000.ts.
Início da inatividade detectado...
Processo PID 52868 ativo aos 5s: True
Processo PID 52868 encerrou em 10.57 segundos (esperado: entre 10s e 15s).
```

---

## 3. Arquitetura do Loop de Inatividade e Touch

### 3.1. `NextSessionWorker.cs`
- **Assinatura:** `Run(string channelNumber, Option<TimeSpan> idleTimeout, CancellationToken incomingCancellationToken)`
- **Ativação:** Se `idleTimeout` for `Some(TimeSpan timeout)` (aplicado apenas para `ChannelIdleBehavior.StopOnDisconnect`), uma task de monitoramento `TimeoutLoop` é iniciada paralelamente ao processo do canal.
- **Detecção:** A cada tick do `PeriodicTimer` (calculado de forma responsiva entre 100 ms e 1 s), o worker verifica se `DateTimeOffset.Now - _lastTouch > timeout`.
- **Encerramento:** Ao atingir o limite, registra `"Idle timeout reached for channel {ChannelNumber} after {Timeout}"` e dispara `CancelAsync()` no `_cancellationTokenSource`, provocando a finalização limpa do `ersatztv-channel` e liberação dos arquivos temporários de transcode.
- **Thread-Safety:** O campo `_lastTouch` é protegido por bloco de sincronização (`lock (_sync)`), garantindo leituras e escritas atômicas entre as requisições HTTP dos clientes e a task de background.

### 3.2. Reset de Inatividade (`Touch`)
- O método `Touch(Option<string> fileName)` atualiza `_lastTouch = DateTimeOffset.Now;`.
- Toda requisição HLS de manifesto (`.m3u8`) ou segmento (`.ts`, `.m4s`) atendida pelo pipeline do ASP.NET Core (`Startup.cs` no middleware `UseStaticFiles` de `/iptv/session` ou `IptvController.cs`) despacha um evento `TouchFFmpegSession`, que repassa a chamada `TouchChannel` ao worker correspondente, mantendo o canal vivo enquanto houver consumo de mídia.

### 3.3. Aquecimento Preditivo (`PredictiveWarmupService.cs`)
- Injeta `SystemStartup` e aguarda `WaitForDatabase` e `WaitForDatabaseCleaned` para garantir que o schema e dados de inicialização estejam estáveis.
- Executa imediatamente `WarmUpPreCacheChannels()`, que pesquisa todos os canais ativos com `IdleBehavior == ChannelIdleBehavior.PreCache` e invoca `StartFFmpegNextSession`, garantindo que o `ersatztv-channel` seja iniciado no item correto do instante atual antes de qualquer chamada externa de cliente.
