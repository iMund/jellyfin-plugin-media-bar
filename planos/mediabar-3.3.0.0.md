# 3.3.0.0 — Logos que faltam, fundo da página, 5 s e zoom estável

Ciclo único com quatro partes, mais a Parte 5 (aba Layout) que fica só em plano e
mockup depois da entrega do zip. Nada de código da Parte 5 neste ciclo.

## Objetivo

1. **Logos:** buscar sozinho o logo que falta nos títulos em alta, sem tocar nas
   imagens que o admin já escolheu.
2. **Fundo:** com `SyncPageBackdrop` ligado, não pintar nada do plugin fora da
   página inicial e não apagar as camadas do Jellyfin.
3. **Tempo:** o slide padrão passa de 12 s para 5 s; valor gravado continua
   valendo.
4. **Zoom:** provar e corrigir o tremor, a falta de pausa e a imagem duplicada.

Regras: versão 3.3.0.0; mesmo nome, GUID, DLL, rotas e pasta de dados; testes
antes do código; suíte inteira, mutação, carga, revisão do diff e revisão de
segurança; sem commit, push, release ou `manifest.json`.

## Linha de base

- 282 testes C#, 40 JS da página, 31 JS de trending/auto-advance, 18 do pacote.
- 43 mutações na 3.2.0.0; carga 10/10 C# e 10/10 JS.
- Código de partida: `main` em `e4b0748` (3.2.0.0 publicada).

---

# Parte 1 — Logos que faltam

## Desenho

Interface separada, sem mexer em `ITrendingLibraryLookup`:

```csharp
public enum LogoRequestOutcome
{
    Attempted, // enfileirou ou consultou; marca a data
    Skipped,   // ausente, bloqueado ou id inválido; não marca
    Failed,    // exceção; não marca
}

public interface ITrendingLogoService
{
    bool HasLogo(string itemId);

    Task<LogoRequestOutcome> RequestLogoAsync(
        Guid itemId,
        CancellationToken cancellationToken);
}
```

`JellyfinTrendingLogoService` (novo, `Services/JellyfinTrendingLogoService.cs`),
com `ILibraryManager`, `IProviderManager` e `IDirectoryService`:

- `HasLogo`: `Guid.TryParse` → `GetItemById` → `item.HasImage(ImageType.Logo, 0)`.
  Id inválido ou item ausente devolve `false`.
- `RequestLogoAsync`:
  1. `GetItemById`; ausente ou `IsLocked` → `Skipped`.
  2. **Série** (`item is Series`) → caminho só-logo:
     `GetAvailableRemoteImages(item, new RemoteImageQuery(string.Empty) { ImageType = ImageType.Logo, IncludeAllLanguages = true, IncludeDisabledProviders = false }, ct)`;
     escolher o primeiro logo com URL, preferindo o idioma preferido do item e
     depois a maior largura; `SaveImage(item, url, ImageType.Logo, null, ct)`;
     `item.UpdateToRepositoryAsync(ItemUpdateType.ImageUpdate, ct)`.
     Sem logo encontrado → `Attempted` (tentativa feita; espera 7 dias).
     Exceção → `Failed`.
     **A persistência é obrigatória:** `SaveImage` grava o arquivo e chama
     `SetImagePath` em memória, mas não salva o item; sem o
     `UpdateToRepositoryAsync`, o logo some no reinício. O controller oficial
     faz o mesmo par (`RemoteImageController.cs:166-169`).
  3. **Demais itens** → `IProviderManager.QueueRefresh` com:
     ```csharp
     var options = new MetadataRefreshOptions(_directoryService)
     {
         MetadataRefreshMode = MetadataRefreshMode.None,
         ImageRefreshMode = MetadataRefreshMode.FullRefresh,
         ReplaceAllImages = false,
         ReplaceImages = Array.Empty<ImageType>(),
         RefreshPaths = new[] { item.Path ?? item.Id.ToString("N", CultureInfo.InvariantCulture) },
     };
     _providers.QueueRefresh(itemId, options, RefreshPriority.Low);
     return LogoRequestOutcome.Attempted;
     ```
     `ReplaceImages` vazio e `ReplaceAllImages=false`; nunca `true`.
     `QueueRefresh` é `void`; devolver `Attempted` depois da chamada, `Failed`
     na exceção. `RefreshPaths` impede que um item com filhos (BoxSet etc.)
     arraste os filhos. O `QueueRefresh` pode atualizar `DateLastRefreshed` do
     item; é o carimbo normal do Jellyfin e fica registrado como efeito.

**Por que a série não usa `QueueRefresh`:** `ProviderManager.QueueRefresh` chama
`Folder.ValidateChildren` e, para `Series`, `SeriesMetadataService.RefreshMetadata`
roda a reconciliação de temporadas e episódios mesmo com
`MetadataRefreshMode=None` (`SeriesMetadataService.cs:61-90, 328-340`). Um logo de
série poderia varrer e alterar temporadas/episódios. O caminho
`GetAvailableRemoteImages` + `SaveImage` + `UpdateToRepositoryAsync` baixa só o
logo. Para filmes e demais itens, `QueueRefresh` é o caminho pedido; ele pode
baixar outras imagens que faltam (não só o logo). O plugin nunca pede
substituição: `ReplaceAllImages=false` e `ReplaceImages` vazio.

Limite do Jellyfin: qualquer refresh de imagem roda `ValidateImages` →
`MergeImages` (`MetadataService.cs:120-143`, `ItemImageProvider.cs:436-477`), e
`MergeImages` aponta uma imagem existente para um arquivo local diferente que
esteja na pasta do item, sem olhar `ReplaceAllImages`. Isso só acontece quando
existe arquivo local (poster.jpg etc.) e é comportamento do Jellyfin, não um
pedido do plugin. O hint é o texto exigido pelo dono e descreve o pedido do
plugin; o caso de arquivo local fica registrado nos riscos.

`TrendingService` ganha o último parâmetro opcional
`ITrendingLogoService? logos = null`; os testes antigos de 6 argumentos continuam
compilando. O DI registra o serviço real antes do `ITrendingService`.

## Fluxo do refresh

1. Buscar o Seerr; montar `matched` e `updated`.
2. Preservar `LogoAttemptedAt` do cache anterior por `MediaType` + `TmdbId`
   (`OrdinalIgnoreCase`), inclusive quando o `ItemId` mudou. Ignorar itens nulos.
3. Salvar o cache uma vez (lista nova já disponível para a barra).
4. Se `logos` existir, contar `withLogo` com `HasLogo` para cada item casado,
   tratando exceção por item.
5. Montar a lista de pedidos somente se `config.TrendingEnabled &&
   config.FetchMissingLogos` e o item não tem logo, com data nula, futura ou com
   **7 dias ou mais**. `Guid.TryParse`; id inválido não entra.
6. Processar os pedidos com no máximo 4 em paralelo
   (`Parallel.ForEachAsync` com `MaxDegreeOfParallelism = 4`), para muitas séries
   não travarem o refresh:
   - `Attempted` → `LogoAttemptedAt = now`, `Interlocked.Increment(ref requests)`;
   - `Skipped` → `Interlocked.Increment(ref skipped)`, não marca;
   - `Failed` → `Interlocked.Increment(ref failed)`, não marca;
   - falha de um item não derruba o refresh (try/catch por item).
7. Salvar o cache de novo, agora com as datas.
8. Uma linha de log:
   `MediaBar trending: {Candidates} candidates, {Matched} matched, {WithLogo} with logo, {Requests} logo requests, {Skipped} skipped, {Failed} failed.`
   Sem URL, chave, TmdbId ou ItemId.

Detalhes:

- `LogoAttemptedAt` (`DateTimeOffset?`, JSON `logoAttemptedAt`) em `TrendingItem`.
- `WithLogo` (`int?`, JSON `withLogo`) em `TrendingRefreshResult`; `null` quando
  não há serviço de logo ou no caminho de cache fresco; número quando há serviço.
- `GetCurrent` copia `LogoAttemptedAt` ao trocar o `ItemId` por
  `resolution.Item`; item nulo no cache é descartado.
- Data futura em `LogoAttemptedAt` conta como vencida (pede de novo).
- `TrendingCachePolicy.IsFresh`/`IsUsable` passam a exigir
  `updatedAt <= now`; data futura do Seerr não vale como cache fresco.
- O cache de 3.2.0.0 não tem a propriedade: desserializa `null` e tenta.
- O caminho de cache fresco não conta logo; o botão de teste usa `RefreshAsync(true)`.

## Configuração e tela

- `PluginConfiguration.FetchMissingLogos` (`bool`, padrão `true`). A chave do
  Seerr continua no arquivo próprio.
- `config.html`, aba Trending:
  - título “Fetch missing logos”;
  - hint exato “Only downloads images that are missing. Existing images are
    never replaced.”;
  - input `data-id="chkFetchMissingLogos"`, `aria-label="Fetch missing logos"`.
- `ConfigPage`:
  - load: `setChecked("chkFetchMissingLogos", config.FetchMissingLogos !== false)`;
  - save: `FetchMissingLogos: checked("chkFetchMissingLogos")`.
- Mensagem do teste:
  ```js
  const logoPart =
    typeof result.withLogo === "number" && Number.isFinite(result.withLogo)
      ? `, ${result.withLogo} with logo`
      : "";
  `${candidates} trending, ${matched} in your library${logoPart}.`
  ```
  `null`/`undefined` omitem; `0` entra como “0 with logo”.

## Testes e mutações da Parte 1

Fakes novos em `tests/plugin-checks/Program.cs`, sem tocar nos existentes:
`FakeTrendingLogoService`, `FakeProviderManager` (DispatchProxy, captura
`QueueRefresh`, `GetAvailableRemoteImages`, `SaveImage`), `FakeDirectoryService`
(DispatchProxy), `RecordingSeries` (override de `UpdateToRepositoryAsync`) e
`ItemsById` no `FakeLibraryManager` (vazio por padrão). `FakeSeerrClient` ganha
`LastApiKey`.

| Teste | Prova | Mutação que tem de falhar |
|---|---|---|
| `HasLogo` com/sem logo, id inválido e ausente | leitura correta | inverter o retorno |
| `QueueRefresh` de filme captura as opções | `MetadataRefreshMode.None`, `ImageRefreshMode.FullRefresh`, `ReplaceAllImages=false`, `ReplaceImages` vazio, `RefreshPaths` com o caminho, `Low`, id certo, `void` chamado | trocar qualquer opção; `ReplaceAllImages=true`; incluir `Logo` em `ReplaceImages`; remover `RefreshPaths` |
| Série usa só-logo, salva e persiste | `GetAvailableRemoteImages` com `ImageType.Logo`, `SaveImage`, `UpdateToRepositoryAsync(ImageUpdate)`; `QueueRefresh` não chamado | chamar `QueueRefresh` para série; não chamar `UpdateToRepositoryAsync`; salvar imagem sem logo |
| Item bloqueado não pede e não marca | `IsLocked` → `Skipped` | ignorar `IsLocked`; marcar data |
| Refresh pede só itens sem logo | pedidos = sem logo | pedir também os com logo |
| `WithLogo` conta os casados | 3 com logo entre 5 | contar candidatos ou pedidos |
| Data nula, 6 dias, exatos 7 dias e 8 dias | 7 dias como limite; 7 pede | trocar 7 por 1/30; usar `>` no lugar de `>=` |
| Data futura pede | relógio para trás | aceitar futuro como fresco |
| Opção desligada = nenhum pedido | `FetchMissingLogos=false` | ignorar a opção |
| Trending desligado no botão de teste = nenhum pedido, mas conta `withLogo` | `TrendingEnabled=false` + `force` | pedir com trending desligado |
| Data preservada por MediaType+TmdbId, inclusive ItemId novo | cache antigo | não copiar; copiar por ItemId |
| Pedido falhou não marca data e não derruba | `Failed`/exceção | marcar antes; deixar a exceção subir |
| Log de uma linha com os números e sem dado sensível | `RecordingLogger` | logar ItemId/URL; duas linhas |
| Config 3.2.0.0 sem `FetchMissingLogos` → `true` | XML antigo | default `false` |
| Config 3.2.0.0 + chave no store continua atualizando | `LastApiKey` = chave do store | ler a chave do XML vazio |
| Cache com item nulo não quebra | lista corrompida | não filtrar nulos |
| `GetCurrent` copia a data sem alterar o cache original | imutabilidade | copiar por referência e zerar |
| Cache com `UpdatedAt` futuro não é fresco | `TrendingCachePolicy` | aceitar futuro |

Compatibilidade: XML no formato da 3.2.0.0 (sem `FetchMissingLogos`, sem
`TrendingApiKey`, com `TrendingUrl`, janela, páginas e `SyncPageBackdrop`) é
desserializado com `XmlSerializer`; um `TrendingService` com
`FakeSeerrApiKeyStore("chave-3.2")` faz o refresh usando essa chave.

---

# Parte 2 — Fundo da página com SyncPageBackdrop

## Problema e causa

- `PageBackdrop.update` pinta sem checar `isHomeVisible`; na carga direta de
  `#/details` ele pinta.
- A camada atual é um `.backdropImage` dentro de `.backdropContainer`; o Jellyfin
  limpa esse nó (`backdrop.js` `clearBackdrop`, `innerHTML=''`) e remove
  `.backdropImage` sem `data-url` a cada rotação. A camada do plugin some.
- `removeRotatorLayers` apaga as camadas do Jellyfin; `clear` não as devolve.
- A camada de baixo é a mesma imagem sem escala; a transparência do slide mostra
  as duas cópias desalinhadas.

## Desenho: duas camadas próprias, nenhuma do Jellyfin tocada

1. **Cópia alinhada por slide** (`div.slideshow-page-backdrop-fill`), primeiro
   filho do `#slides-container`, atrás dos slides:
   - `position:absolute; inset:0; background-size:cover;
     background-repeat:no-repeat; border-radius:5px; z-index:0;
     pointer-events:none`;
   - recebe `background-image` igual ao slide, `maxWidth` igual e
     `kenBurnsZoomIn` com a mesma duração/início; o zoom é aplicado só na fill,
     que tem `will-change: transform`;
   - copia o `background-position` do `object-position` computado do
     `img.backdrop` ativo (plate: `var(--plate-focal) 16%`; marquee de telefone:
     `center 28%`; padrão: `center 20%`), para o recorte casar em todos os
     layouts;
   - copia a `mask-image`/`-webkit-mask-image` computada do
     `.backdrop-container` ativo, para o fade de baixo casar;
   - não duplica os overlays: o `backdrop-overlay` e o `gradient-overlay` do
     slide ficam por cima da fill, e repetir os dois escureceria a imagem na
     transparência do slide;
   - em slide com trailer, recebe `.with-video` (`width:40%`, a mesma máscara
     lateral e `transition: width 1.5s ease-in-out` do slide), para casar com a
     imagem de 40%;
   - como a fill está fora da opacidade do slide, a transparência do slide
     revela a mesma imagem na mesma escala, sem duplicata; a máscara de fade do
     slide encontra a fill alinhada;
   - a fill é pausada por `#slides-container.animations-paused` e desligada por
     `prefers-reduced-motion`/`slideAnimationEnabled=false`.
2. **Camada fixa da página** (`div.slideshow-page-backdrop`), filha do
   `.backgroundContainer`:
   - `position:absolute; inset:0; background-size:cover;
     background-position:center 20%; pointer-events:none; z-index:0`;
   - cobre o `.backdropContainer` do Jellyfin (que tem `z-index:-1`) e o fundo
     base; fica atrás da fill e do `#slides-container`, que são filhos do body
     depois do `#reactRoot`;
   - não é animada; serve para o fundo abaixo da barra e para cobrir as camadas
     do Jellyfin sem apagá-las;
   - opacidade 1 quando há `.backdropContainer .backdropImage` do Jellyfin;
     0.86 quando não há (preserva o brilho do caminho surface antigo); a
     opacidade é reavaliada pelo observer quando o Jellyfin adiciona ou remove
     camada depois do update.
3. **`<body class="mediabar-page-backdrop-active">`** força
   `.backgroundContainer { opacity: 1 !important; }` enquanto a camada está
   ativa, para o `withBackdrop` do Jellyfin (0.86) não escurecer a camada. A
   classe do Jellyfin não é alterada; ao limpar, a opacidade volta.

`PageBackdrop`:

- `update(itemId)`:
  1. `if (!CONFIG.syncPageBackdrop) { this.clear(); return; }`
  2. `if (!isHomeVisible()) { this.clear(); return; }`
  3. item/src ausente → `clear()`.
  4. `.backgroundContainer` ausente → `clear()`.
  5. `lastItemId = itemId`; criar/atualizar a camada fixa; criar/atualizar a fill
     no `#slides-container` (se existir), prepend se preciso; definir imagens,
     duração, `.with-video` e reiniciar a animação da fill quando o item muda
     (na ativação do slide).
  6. Pré-carregar a imagem com `new Image()`; no `load` adicionar
     `mediabar-page-backdrop-active`; no `error` chamar `clear()` e deixar o
     Jellyfin visível.
  7. `startObserver()`.
- `startObserver`: `MutationObserver` em `document.body`
  (`childList`, `subtree`), com `scheduled`/rAF e guarda `isWriting`; se a
  camada fixa, a fill ou o `.backgroundContainer` sumirem (React recriou),
  recria com `update(lastItemId, { restart: false })`; também reavalia a
  opacidade da camada fixa quando o `.backdropContainer` ganha ou perde
  `.backdropImage`; para no `clear`.
- `clear`:
  - para o observer/rAF e o pré-carregamento;
  - remove só `.slideshow-page-backdrop` e `.slideshow-page-backdrop-fill`;
  - remove `mediabar-page-backdrop-active` e `mediabar-animations-paused`;
  - não toca em `.backdropContainer`, nas `.backdropImage` do Jellyfin, no
    inline ou nas classes do `.backgroundContainer`.
- `setConfig` com `syncPageBackdrop` desligado chama `PageBackdrop.clear()`;
  ligado chama `PageBackdrop.update(lastItemId, { restart: false })`. `lastItemId`
  é guardado no update e não é zerado pelo clear.
- `setConfig` com `slideAnimationEnabled=false` remove `animate` do slide ativo,
  da fill e do logo; `true` deixa o próximo slide animar.

A fill é criada por slide/ativação; a camada fixa é uma só. Nada do Jellyfin é
apagado, escondido ou movido.

## Testes e mutações da Parte 2

Novo `tests/page-backdrop.test.mjs`, Chrome headless, `slideshowpure.js` real com
`MediaBarConfig = { Enabled: "Disabled" }` (sem bootstrap), DOM montado antes:
`.backgroundContainer`, `.backdropContainer` com 2 `.backdropImage` do Jellyfin,
`#slides-container` com um slide ativo e `#homeTab`/`.emby-tab-button-active`.

Cenários:

1. `enableBackdrops` ligado, home: a fill existe dentro do `#slides-container`,
   é o primeiro filho, tem a imagem, os overlays e a animação; a camada fixa
   existe dentro do `.backgroundContainer`; as 2 camadas do Jellyfin continuam,
   não são movidas nem apagadas; a fill cobre as duas.
2. Sair para `#/details`: `VisibilityObserver` limpa; fill e camada fixa somem;
   as 2 do Jellyfin continuam; inline/classe do `.backgroundContainer` voltam.
3. Voltar para home: fill e camada fixa voltam com a imagem e a animação.
4. `enableBackdrops` desligado, home: fill e camada fixa aparecem; opacidade
   0.86; sem camadas do Jellyfin.
5. Carga direta em `#/details`: `PageBackdrop.update` não cria fill/camada, não
   adiciona a classe do body e não remove as camadas do Jellyfin.
6. `SyncPageBackdrop=false`: nada é pintado; as camadas do Jellyfin ficam.
7. Pintar, desligar em runtime: limpa; ligar de novo: pinta o `lastItemId`.
8. Jellyfin limpa o `.backdropContainer` (`innerHTML=''`) com a home aberta: a
   fill e a camada fixa continuam; o observer recria a camada fixa se o
   `.backgroundContainer` for substituído.
9. Trailer: a fill fica com 40% de largura, a mesma máscara e a transição de
    largura de 1,5 s; a camada fixa continua embaixo; o zoom da fill dura o
    mesmo que o slide.
10. Plate e marquee: a fill copia o `object-position` computado do slide
    (`var(--plate-focal) 16%` e `center 28%`) e a `mask-image` do
    `.backdrop-container`.
11. Camada do Jellyfin adicionada depois do update: a opacidade da camada fixa
    passa de 0.86 para 1.
12. Imagem quebrada (`src` inválido): a fill/camada não escondem o Jellyfin; a
    classe do body não fica presa.
13. Pausa: com hover/painel/aba escondida, a fill fica `animation-play-state:
    paused` junto com o slide.

| Mutação | Teste que derruba |
|---|---|
| voltar a usar `.backdropContainer` para a camada | 1, 2, 8 |
| remover a guarda `isHomeVisible` | 5 e 6 |
| remover as camadas do Jellyfin | 1, 2, 3, 8 |
| `clear` não remover a fill/camada | 2 e 7 |
| `clear` remover todas as `.backdropImage` | 2 e 3 |
| não restaurar o inline/classe do `.backgroundContainer` | 2 |
| não recriar a camada quando o container muda | 8 |
| `SyncPageBackdrop=false` ainda pintar | 6 |
| desligar em runtime não limpar | 7 |
| fill sem `.with-video` | 9 |
| fill com duração diferente do slide | 9 |
| fill sem a transição de largura | 9 |
| fill sem o `object-position`/máscara do slide | 10 |
| opacidade não reavaliada quando a camada do Jellyfin chega | 11 |
| erro de imagem não limpar | 12 |
| fill não pausar | 13 |

---

# Parte 3 — Tempo padrão de 5 s

- `CONFIG.shuffleInterval`: `12000` → `5000` (comentário “5000 = 5s”).
- `CONFIG_SERVER_DEFAULTS` é clone; passa a 5000 sozinho.
- `WebConfig.ShuffleInterval = -1` continua sentinela; valor gravado vence.
- Não há 12000 na página de configuração nem no README (conferido).
- Testes novos em `tests/trending.test.mjs`:
  - `ShuffleInterval: -1` → `S.CONFIG.shuffleInterval === 5000`;
  - `ShuffleInterval: 7000` → `7000`.
- Mutações: voltar `5000` para `12000` derruba o primeiro; ignorar o valor
  gravado derruba o segundo; `CONFIG_SERVER_DEFAULTS` fixo em 12000 derruba o
  primeiro.

---

# Parte 4 — Zoom estável e sem imagem dupla

## Medição antes

Chromium headless, 1280×800, DPR 1, imagem 3840×2160, CSS real do plugin e do
Jellyfin, slide de 5 s + fade de 0,5 s. Ferramenta `tests/zoom-probe.mjs`;
resultado `/tmp/opencode/zoom/antes.json`.

| Medida | Antes |
|---|---|
| `will-change` do `img.backdrop` | `width` |
| animações do `img.backdrop` | `frostedGlass 1.2s, kenBurnsZoomIn 12s` |
| `transform` em 5,46 s | `matrix(1.06261, …)` (não completou) |
| filtro no `img` em 1 s | `blur(0.285768px)` |
| filtro no `.backdrop-container` | `none` |
| imagem pedida | sem `maxWidth`; `naturalWidth` 3840 |
| tamanho na tela | 1281 px em 1 s → 1344 px em 5,46 s |
| quadros rAF | 297 em 5,46 s; 25 com intervalo > 33 ms (8,4%); 1 > 50 ms; p95 33,3 ms; máx. 95,5 ms |
| Long Animation Frames | 2; 198 ms no total; maior 141 ms |

Causas provadas:

- `will-change: width` não cria camada para o `transform`; o navegador repinta a
  imagem 4K a cada quadro.
- `frostedGlass` (filter + opacity) anima no mesmo elemento do zoom.
- `kenBurnsZoomIn` fixo em 12 s para um slide de 5 s: o zoom nunca completa e o
  crossfade pega duas escalas.
- A camada de baixo é a mesma imagem sem escala; a transparência do slide mostra
  as duas cópias desalinhadas.
- `pauseOnHover` pausa o timer, mas não a animação CSS.

## Correção

### 4.1 Zoom suave

- `.backdrop.animate`:
  ```css
  animation: kenBurnsZoomIn var(--ken-burns-duration, 5500ms) ease-out forwards;
  will-change: transform;
  ```
- Remover `will-change: width` do `.backdrop`; em `.backdrop.with-video`, usar
  `will-change: transform, width`.
- Criar `div.backdrop-media` em volta do `img.backdrop` no `SlideCreator`, com
  `position:absolute; inset:0; z-index:3`; `frostedGlass` vai para
  `.backdrop-media.animate` (`filter` + `opacity` + `will-change: filter,
  opacity` só durante a animação), e o `img` fica só com `kenBurnsZoomIn`. Os
  overlays ficam fora do wrapper, sem blur. O `.logo.animate` mantém
  `frostedGlass`. Um `animationend` de `frostedGlass` remove a classe do wrapper
  ao fim de 1,2 s e libera a camada de filtro; o zoom do `img` continua.
- `activateSlide` reinicia o zoom do slide (remove `animate` do `.backdrop`, do
  `.backdrop-media` e do `.logo`; força reflow; adiciona de novo) e aplica a
  duração `shuffleInterval + fadeTransitionDuration` via
  `style.animationDuration` no `img`, no wrapper e na fill. A duração fica fixa
  na ativação; mudar a config não altera o slide em curso.
- `SlideCreator.backdropMaxWidth()`:
  ```js
  const dpr = window.devicePixelRatio || 1;
  const target = Math.max(window.innerWidth, window.innerHeight * 16 / 9);
  return Math.min(3840, Math.max(320, Math.ceil(target * dpr * 1.1)));
  ```
  O fator 1.1 cobre o zoom final sem ampliar a imagem. `buildImageUrl` ganha o 6º
  parâmetro opcional `maxWidth` e só usa em `Backdrop`; o slide, a fill e a
  camada fixa usam o mesmo valor.
- `quality=60` não muda; o limite 3840 é o 4K de origem.
- `slideAnimationEnabled=false` não adiciona `animate` no slide, na fill ou no
  logo. Desligar em runtime remove as classes e para a animação.
- `prefers-reduced-motion` desliga `kenBurnsZoomIn` e `frostedGlass` no slide, no
  wrapper, no logo e na fill.

### 4.2 Pausa coerente

- `#slides-container.animations-paused` pausa `.backdrop-media.animate`,
  `.backdrop.animate`, `.logo.animate` e `.slideshow-page-backdrop-fill.animate`.
- `SlideshowManager.updateAnimationPlayState()` deriva de
  `isProgressAllowed()` (mouse, `isPaused`, painel, aba escondida, trailer, fora
  da home) e alterna a classe; chamado no início de `setProgressRunning` e de
  `syncAutoAdvance` (antes da guarda do temporizador e da do layout marquee), em
  `activateSlide` e no `VisibilityObserver`. Hover, painel, trailer,
  `visibilitychange` e sair da home passam por `syncAutoAdvance`.
- `animation-play-state: paused` retoma de onde parou.

### 4.3 Sem imagem dupla

A fill dentro do `#slides-container` acompanha a escala e a geometria do slide
(inclusive 66vh, trailer de 40% e zoom), mas não herda a opacidade do slide. A
transparência do slide revela a mesma imagem alinhada; a camada fixa fica abaixo
da fill e cobre as camadas do Jellyfin. Nada de clip-path, nada de cor/posição
nova.

### 4.5 Medição depois

O probe foi atualizado para o DOM novo (`.backdrop-media`,
`.slideshow-page-backdrop-fill` dentro do `#slides-container`,
`.slideshow-page-backdrop` dentro do `.backgroundContainer`), passou a servir a
imagem no tamanho do `maxWidth` e a liberar a camada do filtro no fim do
`frostedGlass`, como o plugin faz. Rodada com `--duration 5500 --max-width 1565`
e imagem de 1565 px (1280×800, DPR 1, 16:9, zoom 1.1). Resultados em
`/tmp/opencode/zoom/depois.json`, `depois-pausa.json` e `depois-reduced.json`.

| Medida | Antes | Depois |
|---|---|---|
| `will-change` do `img.backdrop` | `width` | `transform` |
| animações do `img.backdrop` | `frostedGlass 1.2s, kenBurnsZoomIn 12s` | `kenBurnsZoomIn 5.5s` |
| filtro | no `img`, junto do zoom | no `.backdrop-media`; classe e `will-change` saem no fim de 1,2 s |
| `transform` em 5,46 s | `matrix(1.06261, …)` (não completou) | `matrix(1.1, …)` (completou) |
| imagem pedida | sem `maxWidth`; `naturalWidth` 3840 | `maxWidth=1565`; `naturalWidth` 1565 |
| tamanho na tela | 1281 px em 1 s → 1344 px em 5,46 s | 1306 px em 1 s → 1392 px em 5,46 s |
| quadros rAF | 297 em 5,46 s; 25 > 33 ms (8,4%); 1 > 50 ms; p95 33,3 ms; máx. 95,5 ms | 283 em 5,46 s; 43 > 33 ms (15,2%); 0 > 50 ms; p95 33,4 ms; máx. 49,9 ms |
| Long Animation Frames | 2; 198 ms no total; maior 141 ms | 1; 60 ms |
| pausa (`--pause`) | timer parava, animação não | zoom e fill congelam em 1.05562 de 2 s a 4 s e retomam |
| `prefers-reduced-motion` | não testado no probe | `animation-name: none` no slide, no wrapper e na fill; 0 quadros > 20 ms |

O depois troca as travadas longas (máx. 95,5 ms → 49,9 ms; LoAF 198 → 60 ms)
por mais quadros de ~33 ms, ritmo de 30 fps em parte da animação. A causa
provável é a fill animando junto com o slide e a camada fixa, custo que a Parte 2
trouxe; o p95 ficou igual. O que faltou medir: Jellyfin real com GPU, rede e
decodificação reais, e um aparelho de telefone. O headless usa `--disable-gpu` e
o CSS real do Jellyfin, mas não o app completo.

## Testes e mutações da Parte 4

Novo `tests/zoom.test.mjs` (Chrome headless, CSS real):
- `will-change` do backdrop e da fill é `transform`, não `width`;
- `kenBurnsZoomIn` dura 5,5 s para 5000/500 e 7,5 s para 7000/500;
- `frostedGlass` está no `.backdrop-media`, não no `img`;
- o wrapper e o `img` preenchem o `.backdrop-container` em 1280×800 e no layout
  de telefone;
- `buildImageUrl` inclui `maxWidth` calculado (1280×800 → 1565 no DPR 1);
- DPR 2 → 3129 (fórmula, não “dobro exato”);
- `slideAnimationEnabled=false` não adiciona `animate` e não anima; desligar em
  runtime remove;
- `animations-paused` pausa (`animation-play-state: paused`) e retoma;
- hover, `isPaused`, painel, aba escondida, trailer e sair da home pausam;
- `prefers-reduced-motion` (flag do Chrome) desliga as animações.

No `page-backdrop.test.mjs`: a fill e a camada fixa recebem a mesma duração e a
mesma classe de pausa do slide; o trailer de 40% casa com a fill.

| Mutação | Teste que derruba |
|---|---|
| voltar `will-change: width` | will-change |
| deixar `frostedGlass` no `img` | filter no img |
| voltar 12 s fixo | duração |
| ignorar `fadeTransitionDuration` | duração 7,5 s |
| remover `maxWidth` | URL |
| `maxWidth` sem DPR | teste DPR 2 |
| `maxWidth` sem o fator 1.1 | URL/nitidez |
| wrapper sem posição/tamanho | rect do wrapper |
| não pausar no hover | pausa |
| pausar sem retomar | retomada |
| não pausar ao sair da home | navegação ida e volta |
| `prefers-reduced-motion` ignorado | mídia |
| desligar `slideAnimationEnabled` em runtime não remover | runtime |

---

# Versão e pacote

- `Jellyfin.Plugin.MediaBar.csproj` `<Version>3.3.0.0</Version>`.
- `Properties/AssemblyInfo.cs` `AssemblyVersion("3.3.0.0")`.
- `empacotar.sh` `PLUGIN_VERSION="3.3.0.0"`.
- `tests/plugin-checks/Program.cs` espera `3.3.0.0`.
- `README.md`: pasta `Media Bar Plus_3.3.0.0`; seção de logos, padrão de 5 s e
  correção do zoom no texto.
- `manifest.json`: intocado.
- Zip: `dist/MediaBarPlus-12.0.0.zip`; `./empacotar.sh --check`.

# Riscos e limites

- O `QueueRefresh` só enfileira; o logo chega depois. O botão de teste pode
  mostrar “0 with logo” na primeira rodada e “N with logo” na seguinte.
- O `QueueRefresh` de filme pode baixar outras imagens que faltam (não só o
  logo), porque `FullRefresh` percorre os tipos habilitados. O plugin nunca
  pede substituição (`ReplaceAllImages=false`, `ReplaceImages` vazio), mas o
  `MergeImages` do Jellyfin pode apontar uma imagem para um arquivo local da
  pasta durante o refresh; é comportamento do Jellyfin, fora do controle do
  plugin. O hint é o texto exigido.
- O Jellyfin pode não ter fonte de logo (TMDb sem logo, Fanart.tv ausente); a
  série consulta e espera 7 dias; o filme enfileira e espera 7 dias.
- Falha assíncrona do `QueueRefresh` não é observável; a data é de tentativa,
  como o pedido define. O caminho de série é aguardado e só marca na conclusão.
- O `QueueRefresh` atualiza `DateLastRefreshed`; é o carimbo normal do Jellyfin.
- O `maxWidth` depende do servidor de imagens do Jellyfin; se ele ignorar o
  parâmetro, a imagem continua 4K e o zoom continua mais caro (mas a fill tem
  camada própria de transform).
- A medição é no headless, sem GPU real; `will-change`, transform e duração são
  os mesmos no navegador do dono.
- A Parte 5 (aba Layout) fica para depois da entrega: plano
  `planos/layout-por-aparelho.md` e mockup `planos/mockup-aba-layout.html`, sem
  código até o ok do dono.

# Resultado (3.3.0.0)

- C#: 330 verificações, 0 falhas (`tests/plugin-checks`).
- JS: 91 testes, 0 falhas (43 config, 33 trending/auto-advance, 6 zoom, 9 fundo).
- Pacote: 18 testes, 0 falhas.
- Mutações novas: 11 C# + 22 JS = 33; todas derrubaram o teste esperado. As
  duas que não derrubaram na primeira passada acharam testes fracos (limite de
  7 dias sem relógio fixo e cenário “trending desligado” só com item com logo);
  o teste e o serviço foram corrigidos (relógio injetável e item sem logo).
- Carga: 10/10 C# (330 ok cada) e 10/10 JS (90 testes cada; a suíte final tem
  91).
- Medição do zoom: tabela 4.5; depois com 5,5 s, `maxWidth=1565`, `transform`
  1.1, pausa congelando em 1.05562 e reduced motion sem animação.
- Zip: `dist/MediaBarPlus-12.0.0.zip`, 117.552 bytes, MD5
  `6ed230063e1af7bea921e93f470fee5e`, SHA256
  `3e07b9669c3c2f3472ee72c2a826313f8c46bfa8a6d302d419741d9d7ebf8b6b`;
  `meta.json` e DLL em 3.3.0.0, mesmo GUID `9d98372c-f86d-4053-b058-403201e4484b`,
  mesmo nome e mesma DLL.
- Fora deste ciclo até aqui: commit, push, release e `manifest.json`; Parte 5 só em
  plano e mockup.

## Publicação (08/12/2026)

- Commit de código, testes e docs: `e8d6c0e` — “3.3.0.0: logos em alta, fundo, 5 s e zoom” (20 arquivos).
- Tag anotada `v3.3.0.0` em `e8d6c0e`, enviada para `origin` junto com `main`.
- Release: https://github.com/iMund/jellyfin-plugin-media-bar/releases/tag/v3.3.0.0
- Asset `MediaBarPlus-12.0.0.zip`, 117.552 bytes; MD5
  `6ed230063e1af7bea921e93f470fee5e`, SHA256
  `3e07b9669c3c2f3472ee72c2a826313f8c46bfa8a6d302d419741d9d7ebf8b6b`; baixado de
  volta e conferido byte a byte com o zip testado.
- `manifest.json` com a entrada 3.3.0.0 (checksum MD5, link do asset e changelog).
- Fora do commit: `planos/mockup-painel-moonbase.html`, `planos/mockup-trending.html`
  e `planos/mockup-aba-layout.png`.

## Validação do dono (08/12/2026)

Jellyfin 12 limpo, atualização pelo catálogo com o zip de MD5
`6ed230063e1af7bea921e93f470fee5e`:

- Instalou a 3.2.0.0, gravou configuração e chave do Seerr pela rota `Secrets`,
  atualizou para a 3.3.0.0 e reiniciou uma vez.
- Só a 3.3.0.0 ficou ativa; a 3.2.0.0 apareceu como `Superseded`.
- Configuração mantida: `TrendingEnabled`, URL, janela e páginas.
  `FetchMissingLogos = true`; `ShuffleInterval` do servidor em `-1` e o script
  servido com `shuffleInterval: 5000`.
- Chave do Seerr mantida no arquivo `0600`, fora do XML, do GET da configuração
  e dos logs. `Secrets` em branco mantém a chave; 513 caracteres, clear + chave
  e controle resultaram em 400; a rota antiga não troca a chave; `Remove` apaga
  e a chave não volta depois de reiniciar; usuário comum recebe 403.
- Único erro no log: falta do File Transformation no servidor de teste,
  esperado.
- Não testado pelo dono: o visual no navegador (zoom, fundo e logos baixados de
  verdade). Fica para a conferência da manhã.
- Pronto para o dono autorizar commit e release.

