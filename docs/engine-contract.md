# HMCast 3.0 — Contrato do Motor de Streaming (BYOE — Bring Your Own Engine)

O HMCast segue o modelo **BYOE (Bring Your Own Engine)**: ele define o contrato de comunicação (formatos JSON de configuração de canal e playout, além de convenções de CLI), permitindo que qualquer binário externo compatível (como o `ersatztv-channel` / ErsatzTV Next) seja utilizado como motor de transmissão.

> **Papel na Arquitetura em 3 Camadas:** dentro da arquitetura do HMCast 3.0, o motor externo BYOE atua na **Camada 3B (Serviços / Motor Externo)**. Ele é isolado das camadas de Apresentação e Aplicação e consome exclusivamente os contratos de configuração e playout gerados a partir dos modelos de domínio. Veja a visão completa das camadas e regras de fronteira em [architecture.md](architecture.md).

---

## 1. Resolução do Binário do Motor

O HMCast resolve o caminho do executável do motor na seguinte ordem de precedência:

1. **Banco de Dados (`ConfigElementKey.ChannelEnginePath`)**: configurado na interface web em **Configurações > FFmpeg > Caminho do Motor de Streaming**. O campo é opcional na interface: se deixado em branco, o HMCast utiliza os fallbacks abaixo. Quando preenchido, deve apontar para o caminho completo do arquivo executável do motor (validado com `File.Exists`), embora o resolvedor em runtime também aceite um diretório contendo `ersatztv-channel` (ou `ersatztv-channel.exe` no Windows). Se configurado, o arquivo **deve existir** (não há fallback silencioso em caso de caminho inválido).
2. **Variável de Ambiente (`ETV_NEXT_FOLDER`)**: pasta (ou caminho direto) contendo o executável do motor.
3. **Fallback de Desenvolvimento (`AppContext.BaseDirectory`)**: diretório base da aplicação (ou do processo em execução).

---

## 2. Convenção de CLI e `--version`

### Verificação de Versão (`--version`)
O HMCast executa o binário configurado com o argumento `--version`:

```bash
ersatztv-channel --version
```

- **Código de saída esperado:** `0`
- **Saída padrão (`stdout`):** string contendo a versão do motor (ex.: `ersatztv-channel 0.2.3-4834f8c3-develop` ou `0.2.3`). O HMCast remove o prefixo `ersatztv-channel` e espaços extras (`Trim()`) para exibição na tela de Configurações e nos logs de inicialização.

---

## 3. Contrato JSON: `channel_config`

- **Versão do esquema (`version`):** `https://ersatztv.org/channel/version/0.1.2`
- **Modelo C#:** `ErsatzTV.Core.Next.Config.ChannelConfig` (serializado por `ChannelConfigConverter`).

### Campos Principais

| Campo | Obrigatório | Tipo | Descrição |
|---|---|---|---|
| `version` | Recomendado | `string` | URI da versão do esquema (`https://ersatztv.org/channel/version/0.1.2`). |
| `ffmpeg` | **Sim** | `object` | Caminhos e configuração do FFmpeg (`ffmpeg_path`, `ffprobe_path`, `reports_folder`, `disabled_filters`, `preferred_filters`). |
| `normalization` | **Sim** | `object` | Configuração de normalização de `video`, `audio` e `subtitle` (opcional). |
| `playout` | **Sim** | `object` | Pasta dos arquivos JSON de playout (`folder`) e início virtual (`virtual_start`, RFC3339). |
| `fallback` | Não | `object` | Comportamento quando não há item válido (`duration_seconds`, `show_error`). |

### Exemplo Mínimo de `channel_config.json`

```json
{
  "version": "https://ersatztv.org/channel/version/0.1.2",
  "ffmpeg": {
    "ffmpeg_path": "/usr/bin/ffmpeg",
    "ffprobe_path": "/usr/bin/ffprobe",
    "reports_folder": "/var/lib/hmcast/ffmpeg-reports"
  },
  "normalization": {
    "video": {
      "mode": "transcode",
      "format": "h264",
      "bit_depth": 8,
      "width": 1920,
      "height": 1080,
      "bitrate_kbps": 4000,
      "buffer_kbps": 8000,
      "scaling_mode": "scale_and_pad",
      "deinterlace": false
    },
    "audio": {
      "mode": "transcode",
      "format": "aac",
      "bitrate_kbps": 192,
      "buffer_kbps": 384,
      "channels": 2,
      "sample_rate_hz": 48000
    }
  },
  "playout": {
    "folder": "/var/lib/hmcast/playouts/1",
    "virtual_start": "2026-04-13T00:00:00.000-03:00"
  },
  "fallback": {
    "duration_seconds": 60,
    "show_error": true
  }
}
```

---

## 4. Contrato JSON: `playout`

- **Versão do esquema (`version`):** `https://ersatztv.org/playout/version/0.0.7`
- **Modelo C#:** `ErsatzTV.Core.Next.Playout` (gerado por `PlayoutItemConverter` e `SyncNextPlayoutHandler`).
- **Nomenclatura dos arquivos na pasta `playout.folder`:** `{startMs}_{finishMs}.json` em milissegundos Unix (`ToUnixTimeMilliseconds()`), ex.: `1776049200000_1776135600000.json`.

### Campos Principais

| Campo | Obrigatório | Tipo | Descrição |
|---|---|---|---|
| `version` | **Sim** | `string` | URI da versão do esquema (`https://ersatztv.org/playout/version/0.0.7`). |
| `items` | **Sim** | `array` | Lista ordenada de `PlayoutItem` para a janela de tempo. |

#### Campos de cada `PlayoutItem`

| Campo | Obrigatório | Tipo | Descrição |
|---|---|---|---|
| `id` | **Sim** | `string` | Identificador único e estável do item no playout. |
| `start` | **Sim** | `string` | Timestamp de início em RFC3339 (ex.: `2026-04-13T00:24:21.527-03:00`). |
| `finish` | **Sim** | `string` | Timestamp de término em RFC3339. |
| `source` | Condicional* | `object` | Fonte padrão compartilhada (`source_type`: `local`, `lavfi`, `http`, `rtsp`, `script`, `dynamic`; `path` / `uri` / `params` / `command`, `in_point_ms`, `out_point_ms`, `probe_hint`). |
| `tracks` | Condicional* | `object` | Seleção individual de faixas (`video`, `audio`, `subtitle`). |
| `graphics` | Não | `array` | Camadas gráficas (marcas d'água / overlays) sobre o vídeo principal. |

\* Pelo menos um de `source` ou `tracks` (com fontes próprias) deve estar presente.

### Exemplo Mínimo de `playout.json`

```json
{
  "version": "https://ersatztv.org/playout/version/0.0.7",
  "items": [
    {
      "id": "101",
      "start": "2026-04-13T00:00:00.000-03:00",
      "finish": "2026-04-13T00:30:00.000-03:00",
      "source": {
        "source_type": "local",
        "path": "/media/movies/sample.mkv",
        "in_point_ms": 0,
        "out_point_ms": 1800000
      }
    }
  ]
}
```
