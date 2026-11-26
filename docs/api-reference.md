# HMCast 3.0 — Referência da API REST e Modo Headless (`--api-only`)

Este documento descreve como executar o HMCast em modo headless (`--api-only`), como autenticar chamadas na API REST e os principais endpoints disponíveis em `/api/*` e OpenAPI.

---

## 1. Modo Headless (`--api-only`)

O modo `--api-only` inicia o servidor HTTP (ASP.NET Core + Kestrel), os Controllers da API REST, o documento OpenAPI (`/openapi/v1.json`), os Workers em segundo plano e os endpoints de streaming IPTV/HDHomeRun, **sem** registrar nem servir a interface Blazor Server (`/` retorna `404 Not Found`).

### Como iniciar

```bash
dotnet run --project ErsatzTV -- --api-only
```

Ou via executável publicado / variável de ambiente:

```bash
ErsatzTV.exe --api-only
# ou
ETV_API_ONLY=true ErsatzTV.exe
```

### Comportamento no modo `--api-only`

- `GET /openapi/v1.json` -> `200 OK` (especificação OpenAPI 3.x do grupo `general`, disponível mesmo em `Production`).
- `GET /api/health` -> `200 OK` (status básico de prontidão do banco e índice de busca).
- `GET /` -> `404 Not Found` (Blazor Server e Razor Pages não são servidos).
- Endpoints IPTV (`/iptv/*`, `/discover.json`, `/device.xml`, `/lineup.json`, `/lineup_status.json`) e `/artwork/*` continuam ativos.

---

## 2. Autenticação (`X-Etv-Api-Key`)

Todas as rotas `/api/*` (exceto `GET /api/health`) exigem autenticação via header HTTP `X-Etv-Api-Key`.

A chave é armazenada em `api-secrets.json` na pasta de configuração do HMCast (`ETV_CONFIG_FOLDER`).

```bash
curl -H "X-Etv-Api-Key: SUA_CHAVE_AQUI" http://localhost:8409/api/channels
```

Requisições sem o header ou com chave inválida retornam `401 Unauthorized`.

---

## 3. Endpoints Principais (`/api/*`)

### Saúde do Sistema (`Health`)

| Método | Rota | Auth | Descrição |
|---|---|---|---|
| `GET` | `/api/health` | Público | Retorna estado básico (`isDatabaseReady`, `isSearchIndexReady`, `status`). |
| `GET` | `/api/health/checks` | `X-Etv-Api-Key` | Lista os resultados detalhados dos health checks (`?refresh=true` opcional). |
| `GET` | `/api/version` | `X-Etv-Api-Key` | Retorna `apiVersion` e `appVersion`. |

```bash
curl http://localhost:8409/api/health
curl -H "X-Etv-Api-Key: $API_KEY" "http://localhost:8409/api/health/checks?refresh=true"
```

### Canais (`Channels`)

| Método | Rota | Auth | Descrição |
|---|---|---|---|
| `GET` | `/api/channels` | `X-Etv-Api-Key` | Lista todos os canais (`ChannelResponseModel`). |
| `GET` | `/api/channels/{id}` | `X-Etv-Api-Key` | Obtém detalhes de um canal (`ChannelViewModel`). |
| `POST` | `/api/channels` | `X-Etv-Api-Key` | Cria um novo canal. |
| `PUT` | `/api/channels` | `X-Etv-Api-Key` | Atualiza um canal existente. |
| `DELETE` | `/api/channels/{id}` | `X-Etv-Api-Key` | Remove um canal. |
| `GET` | `/api/channels/{channelId}/timeline` | `X-Etv-Api-Key` | Retorna a timeline unificada paginada do canal. |
| `POST` | `/api/channels/{channelNumber}/playout/reset` | `X-Etv-Api-Key` | Enfileira reset do playout do canal. |
| `POST` | `/api/channels/{channelNumber}/playout/refresh` | `X-Etv-Api-Key` | Enfileira refresh do playout do canal. |
| `POST` | `/api/channels/{channelNumber}/playout/future/toggle` | `X-Etv-Api-Key` | Cria ou alterna playout futuro do canal. |

```bash
curl -H "X-Etv-Api-Key: $API_KEY" http://localhost:8409/api/channels
curl -H "X-Etv-Api-Key: $API_KEY" http://localhost:8409/api/channels/1
curl -X POST -H "X-Etv-Api-Key: $API_KEY" http://localhost:8409/api/channels/1/playout/refresh
```

### Playouts (`Playouts`)

| Método | Rota | Auth | Descrição |
|---|---|---|---|
| `GET` | `/api/playouts` | `X-Etv-Api-Key` | Lista playouts paginados (`query`, `pageNumber`, `pageSize`). |
| `GET` | `/api/playouts/{id}` | `X-Etv-Api-Key` | Obtém um playout por ID. |
| `PUT` | `/api/playouts/{id}/enabled` | `X-Etv-Api-Key` | Habilita ou desabilita um playout (`{"isEnabled": true}`). |
| `DELETE` | `/api/playouts/{id}` | `X-Etv-Api-Key` | Remove um playout. |

```bash
curl -H "X-Etv-Api-Key: $API_KEY" "http://localhost:8409/api/playouts?pageNumber=1&pageSize=20"
curl -X PUT -H "X-Etv-Api-Key: $API_KEY" -H "Content-Type: application/json" \
  -d '{"isEnabled":true}' http://localhost:8409/api/playouts/1/enabled
```

### Layouts de Tela (`ScreenLayouts`)

| Método | Rota | Auth | Descrição |
|---|---|---|---|
| `GET` | `/api/screen-layouts` | `X-Etv-Api-Key` | Lista todos os layouts de tela. |
| `GET` | `/api/screen-layouts/{id}` | `X-Etv-Api-Key` | Obtém detalhes completos de um layout de tela. |
| `DELETE` | `/api/screen-layouts/{id}` | `X-Etv-Api-Key` | Remove um layout de tela. |

```bash
curl -H "X-Etv-Api-Key: $API_KEY" http://localhost:8409/api/screen-layouts
```

### Perfis FFmpeg e Resoluções (`FFmpeg`)

| Método | Rota | Auth | Descrição |
|---|---|---|---|
| `GET` | `/api/ffmpeg/profiles` | `X-Etv-Api-Key` | Lista perfis FFmpeg. |
| `POST` | `/api/ffmpeg/profiles/new` | `X-Etv-Api-Key` | Cria um perfil FFmpeg. |
| `PUT` | `/api/ffmpeg/profiles/update` | `X-Etv-Api-Key` | Atualiza um perfil FFmpeg. |
| `DELETE` | `/api/ffmpeg/delete/{id}` | `X-Etv-Api-Key` | Remove um perfil FFmpeg. |
| `GET` | `/api/ffmpeg/resolution/by-name/{name}` | `X-Etv-Api-Key` | Obtém resolução pelo nome. |

```bash
curl -H "X-Etv-Api-Key: $API_KEY" http://localhost:8409/api/ffmpeg/profiles
```

### Configurações (`Settings`)

| Método | Rota | Auth | Descrição |
|---|---|---|---|
| `GET` | `/api/settings/playout` | `X-Etv-Api-Key` | Obtém configurações de playout. |
| `PUT` | `/api/settings/playout` | `X-Etv-Api-Key` | Atualiza configurações de playout. |
| `GET` | `/api/settings/xmltv` | `X-Etv-Api-Key` | Obtém configurações de XMLTV. |
| `PUT` | `/api/settings/xmltv` | `X-Etv-Api-Key` | Atualiza configurações de XMLTV. |
| `GET` | `/api/settings/logging` | `X-Etv-Api-Key` | Obtém configurações de logging. |
| `PUT` | `/api/settings/logging` | `X-Etv-Api-Key` | Atualiza configurações de logging. |

```bash
curl -H "X-Etv-Api-Key: $API_KEY" http://localhost:8409/api/settings/playout
```

### Bibliotecas (`Libraries`)

| Método | Rota | Auth | Descrição |
|---|---|---|---|
| `GET` | `/api/libraries` | `X-Etv-Api-Key` | Lista bibliotecas configuradas. |
| `GET` | `/api/libraries/{id}/folders` | `X-Etv-Api-Key` | Lista pastas relativas com mídia na biblioteca. |
| `POST` | `/api/libraries/{id}/scan` | `X-Etv-Api-Key` | Enfileira scan da biblioteca. |
| `POST` | `/api/libraries/{id}/scan-show` | `X-Etv-Api-Key` | Enfileira scan de uma série específica. |

```bash
curl -H "X-Etv-Api-Key: $API_KEY" http://localhost:8409/api/libraries
curl -X POST -H "X-Etv-Api-Key: $API_KEY" http://localhost:8409/api/libraries/1/scan
```

### Sessões, Coleções Inteligentes e Manutenção

| Método | Rota | Auth | Descrição |
|---|---|---|---|
| `GET` | `/api/sessions` | `X-Etv-Api-Key` | Lista sessões HLS ativas. |
| `DELETE` | `/api/session/{channelNumber}` | `X-Etv-Api-Key` | Encerra a sessão ativa de um canal. |
| `GET` | `/api/collections/smart` | `X-Etv-Api-Key` | Lista coleções inteligentes. |
| `POST` | `/api/collections/smart/new` | `X-Etv-Api-Key` | Cria coleção inteligente. |
| `PUT` | `/api/collections/smart/update` | `X-Etv-Api-Key` | Atualiza coleção inteligente. |
| `DELETE` | `/api/collections/smart/delete/{id}` | `X-Etv-Api-Key` | Remove coleção inteligente. |
| `GET` | `/api/maintenance/gc` | `X-Etv-Api-Key` | Executa coleta de memória (`?force=true` opcional). |
| `POST` | `/api/maintenance/empty_trash` | `X-Etv-Api-Key` | Esvazia a lixeira. |
| `POST` | `/api/maintenance/clean_artwork` | `X-Etv-Api-Key` | Limpa cache de artwork órfão. |
