# HMCast 3.0 — Arquitetura em 3 Camadas e Regras de Fronteira

Este documento descreve a arquitetura em **3 camadas isoladas** do HMCast 3.0, as regras de dependência entre projetos e o guia prático para saber onde colocar cada novo componente.

---

## 1. Visão Geral das 3 Camadas Isoladas

O fluxo de dependências é estritamente unidirecional (de cima para baixo, mediado por abstrações no núcleo de domínio):

```mermaid
flowchart TD
    L1["<b>Camada 1 — Apresentação</b><br/>ErsatzTV/Pages/ (Blazor Server) &bull; ErsatzTV/Controllers/ (REST/IPTV)<br/><i>Só injeta IMediator + ViewModels/DTOs</i>"]
    L2["<b>Camada 2 — Aplicação</b><br/>ErsatzTV.Application<br/><i>Commands, Queries, Handlers (MediatR) e DTOs</i>"]
    CORE["<b>Núcleo de Domínio</b><br/>ErsatzTV.Core<br/><i>Entidades, Regras de Domínio, Interfaces de Repositório e Serviços</i>"]
    L3A["<b>Camada 3A — Dados &amp; Integrações</b><br/>ErsatzTV.Infrastructure<br/><i>EF Core (TvContext), Repositórios, Lucene, Plex/Emby/Jellyfin</i>"]
    L3B["<b>Camada 3B — Serviços &amp; Motor Externo (BYOE)</b><br/>ErsatzTV.Scanner &bull; FFmpeg &bull; ersatztv-channel<br/><i>Indexação de mídia, transcodificação e transmissão</i>"]

    L1 -->|IMediator + DTOs| L2
    L2 -->|Usa entidades e interfaces| CORE
    L3A -->|Implementa interfaces de| CORE
    L3B -->|Opera sobre contratos de| CORE
```

### Resumo das Camadas

| Camada | Projetos / Pastas | Responsabilidade | O que pode referenciar | O que é PROIBIDO |
|---|---|---|---|---|
| **Camada 1 — Apresentação** | `ErsatzTV/Pages/`, `ErsatzTV/Controllers/` | Telas Blazor Server (MudBlazor), endpoints REST/IPTV, validação de entrada e resposta HTTP/UI. | `IMediator`, DTOs/ViewModels, serviços de UI (`NavigationManager`, `ISnackbar`, `IDialogService`, `IJSRuntime`, `PersistentComponentState`, `IStringLocalizer<T>`). | `ErsatzTV.Infrastructure`, `TvContext`, `IDbContextFactory`, repositórios concretos ou lógica de negócio direta. |
| **Camada 2 — Aplicação** | `ErsatzTV.Application` | Casos de uso (CQRS via MediatR: Commands, Queries, Notifications, Handlers), orquestração e mapeamento para DTOs. | `ErsatzTV.Core` (entidades, interfaces de repositório/serviço, regras de domínio) e DTOs. | `<ProjectReference>` para `ErsatzTV.Infrastructure`, `TvContext`, `IDbContextFactory`, EF Core direto ou código de UI. |
| **Camada 3A — Dados & Integrações** | `ErsatzTV.Infrastructure` | Persistência (EF Core `TvContext`, SQLite/MySQL), implementações de repositórios, busca Lucene, clientes Plex/Emby/Jellyfin. Registro centralizado em `InfrastructureModule.AddInfrastructureServices(...)`. | `ErsatzTV.Core` (implementa suas interfaces). | Conhecer ou depender de `ErsatzTV/Pages/`, `Controllers/` ou `ErsatzTV.Application` para lógica de UI. |
| **Camada 3B — Serviços & Motor Externo** | `ErsatzTV.Scanner`, FFmpeg, Motor BYOE (`ersatztv-channel`) | Varredura de bibliotecas em processo isolado, execução de FFmpeg/FFprobe e motor externo de streaming via contrato JSON/CLI (ver [engine-contract.md](engine-contract.md)). | Contratos e modelos de `ErsatzTV.Core` (ex.: `ErsatzTV.Core.Next`). | Acessar o banco de dados diretamente fora dos contratos definidos ou acoplar UI ao binário do motor. |

---

## 2. Regras de Fronteira Explícitas

1. **Apresentação (`ErsatzTV/Pages/` e `ErsatzTV/Controllers/`)**
   - Toda comunicação com dados ou casos de uso passa por `IMediator.Send(...)`.
   - Páginas `.razor` só podem usar `@inject` da whitelist aprovada: `IMediator`, `NavigationManager`, `ISnackbar`, `IDialogService`, `IJSRuntime`, `PersistentComponentState`, `IStringLocalizer<T>` (e `ILogger<T>` quando necessário).
   - É proibido `using ErsatzTV.Infrastructure`, `TvContext` ou `IDbContextFactory` em `Pages/` e `Controllers/`.

2. **Aplicação (`ErsatzTV.Application`)**
   - `ErsatzTV.Application.csproj` referencia **apenas** `ErsatzTV.Core.csproj` (nunca `ErsatzTV.Infrastructure.csproj`).
   - Handlers recebem **interfaces** definidas em `ErsatzTV.Core` (ex.: repositórios ou serviços de domínio/infraestrutura) via injeção de dependência.
   - É proibido usar `TvContext` ou `IDbContextFactory` em qualquer arquivo de `ErsatzTV.Application`.

3. **Dados & Serviços (`ErsatzTV.Infrastructure` e Camada 3B)**
   - Toda implementação concreta de acesso a banco (`TvContext`), repositórios, Lucene, clientes externos (Plex/Emby/Jellyfin) e adaptadores do motor BYOE vive na Camada 3.
   - O registro no contêiner de DI deve passar por `InfrastructureModule.AddInfrastructureServices(...)` em `ErsatzTV.Infrastructure/InfrastructureModule.cs`.
   - O motor externo BYOE (`ersatztv-channel`) compõe a **Camada 3B** e se comunica exclusivamente pelo contrato documentado em [engine-contract.md](engine-contract.md).

---

## 3. Guia Prático: Onde vai cada coisa?

### Onde vai um novo serviço?
1. Defina a **interface** (e eventuais modelos de entrada/saída) em `ErsatzTV.Core/Interfaces/...`.
2. Crie a **implementação concreta** em `ErsatzTV.Infrastructure/...` (ou em `ErsatzTV.Scanner` se pertencer ao processo de scan).
3. Registre a interface → implementação em `ErsatzTV.Infrastructure/InfrastructureModule.cs` dentro de `AddInfrastructureServices(...)`.
4. Consuma apenas a **interface** nos handlers de `ErsatzTV.Application`.

### Onde vai uma nova tela?
1. Crie os arquivos `.razor` (e `.razor.cs` se necessário) em `ErsatzTV/Pages/...`.
2. Crie os arquivos de localização `.resx` (EN) e `.pt-br.resx` e a classe âncora em `ErsatzTV/Locals/...`.
3. Injete apenas `IMediator` e serviços de UI permitidos (`ISnackbar`, `IDialogService`, `NavigationManager`, `IStringLocalizer<T>`, etc.).
4. Crie os Commands/Queries/ViewModels correspondentes em `ErsatzTV.Application/...` para alimentar a tela.
5. Adicione o link da nova página no menu lateral (`ErsatzTV/Shared/MainLayout.razor` ou componente de navegação vigente).

### Onde vai uma nova regra de negócio?
- **Regra intrínseca de entidade / invariante de domínio** (validações de estado, cálculos puros sobre entidades, enums de domínio): vai em `ErsatzTV.Core` (nas entidades, value objects ou serviços de domínio).
- **Regra de caso de uso / fluxo** (orquestrar repositórios, validar permissões/fluxo, disparar eventos ou comandos): vai no **Handler** correspondente em `ErsatzTV.Application`.
- **Nunca** coloque regra de negócio em `.razor`, em `Controllers/` ou dentro de queries SQL/repositórios na `Infrastructure`.

### Onde vai um novo endpoint REST?
1. Crie ou atualize um controller em `ErsatzTV/Controllers/...` (Camada 1).
2. O controller deve apenas receber a requisição HTTP, validar o payload básico/rota e delegar via `IMediator.Send(...)` para um Command ou Query em `ErsatzTV.Application`.
3. Mapeie o resultado do handler para o código HTTP adequado (`Ok`, `NotFound`, `BadRequest`, `NoContent`, etc.).
4. Documente o novo endpoint em [api-reference.md](api-reference.md) quando aplicável.
