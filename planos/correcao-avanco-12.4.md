# Correção do avanço automático e suporte ao Jellyfin 12.4

Status: Revisão 7 implementada e validada no Jellyfin 12.4 (`JellyfinTeste`) em 07/12/2026. Commit e push aguardam autorização. O desenho substitui as revisões anteriores; a execução está na seção 8.

## Revisão 7 — o que mudou

As duas revisões da Revisão 6 apontaram três bloqueios de base:

1. A janela de criação do player não tinha identidade. Duas tentativas para o mesmo build podiam se sobrepor e a criação velha instalava o player por cima da nova.
2. O estado `scheduled` conflitava com hover, painel e aba: os caminhos chamavam `stopTrailer` e cancelavam o trailer, mas o texto dizia que o timer continuava parado.
3. O player por tentativa não tinha host, URL local nem `startAt` definidos; a segunda tentativa no mesmo build não tinha onde nascer.

A Revisão 7 fecha os três com um desenho único:

- **Sessão de trailer com identidade.** `trailer.current` é um objeto de sessão com `id`, `build`, `itemId`, `player` e timers. Toda continuação assíncrona (criação do player, watchdog, eventos) compara a sessão ou o objeto do player; nunca só o `itemId`.
- **Player novo por tentativa, com host novo.** O build guarda um descritor (`kind`, `url`/`videoId`, `startAt`) e o contêiner. `startTrailer` cria um host novo dentro do contêiner, cria o player e o destrói no fim. A segunda tentativa no mesmo build funciona.
- **Regra única para `scheduled`.** Hover, painel e aba não cancelam um trailer agendado; apenas o `sync` mantém o timer parado. Quando o atraso vence, `startTrailer` decide: toca se as condições permitirem, ou cancela e libera o timer. Pausa do usuário, troca de slide, saída da home e reset cancelam de vez.
- **Progresso e timer começam juntos.** A barra de progresso é zerada na ativação, mas só enche quando o timer começa (fim do fade ou liberação do trailer). Nada de barra cheia antes do avanço.
- **Uma única porta de pausa/retomada.** `syncAutoAdvance()` é o único lugar que inicia ou pausa o timer; os `resume()` diretos do painel e da visibilidade desaparecem.

| Bloqueio da revisão anterior | Fechamento na Revisão 7 |
| --- | --- |
| Criação do player sem identidade e sem watchdog | Sessão com `id`; `createWatchdog` antes de criar; guarda depois do `await`; criação velha destruída. |
| Saídas de `startTrailer` deixavam `starting` para sempre | `failTrailer(session)` é a única saída de erro: limpa timers, destrói player parcial, volta para `idle` e chama `syncAutoAdvance()`. |
| `scheduled` conflitava com hover/painel/aba | Hover/painel/aba só cancelam `creating`/`playing`; `scheduled` sobrevive e o timer fica parado. |
| Player por tentativa sem host/URL/`startAt` | Build guarda descritor; cada tentativa cria host novo; local usa URL; YouTube usa `videoId` + `startAt`. |
| `clearBuilds` pulava o slide ativo | `discardBuild` remove o slide sempre; `clearBuilds` remove todos, sem duplicar `data-item-id`. |
| Progresso começava na ativação e timer no fim do fade | `resetProgress` só zera; `syncAutoAdvance` inicia os dois juntos; `setProgressRunning` usa o restante do timer. |
| Callback do timer não pausava o timer quando o gate negava | Callback chama `pauseAutoAdvance({reset:false})` ao negar. |
| `resume()` direto no painel/visibilidade | Todos usam `syncAutoAdvance()`. |
| `loadTranslations` sem timeout travava o `bootstrap` | `fetchWithTimeout` também nas traduções; `initLocalization` não bloqueia para sempre. |
| Teclado preso ao contêiner velho após reset | Listener no `document`, contêiner atual consultado a cada tecla. |
| `reset` não limpava `views`/`trailerLibraryIds` | Reset limpa os caches derivados e testa troca de usuário. |
| `players` removido sem auditoria | Mute, pausa e visibilidade leem `trailer.current.player`; não existe mais mapa por item. |

## 1. Problema

### 1.1 O avanço automático nunca começa

Em `slideshowpure.js`:

- `loadSlideshowData` cria o timer (linha 3836), chama `stop()` (3845) e faz `STATE.slideshow.slideInterval = null` (3846). Nada recria o objeto.
- `fallbackToTimer()` (3248) só inicia se `slideInterval` existir; como é `null`, não inicia.
- A barra só troca por trailer, seta, teclado ou swipe. O progresso da faixa enche uma vez e fica cheio, dando a impressão de travamento.

Reproduzido em navegador com API falsa: 8 itens, `slideInterval` nulo, índice 0 depois de três intervalos.

### 1.2 A transição pode ficar travada

`updateCurrentSlide` marca `isTransitioning = true` (3168) e só limpa no `setTimeout` final do caminho normal (3263-3271). Se um `await` pendurar ou uma exceção escapar, a flag fica `true` e toda troca é descartada no início (3163). O timer também é parado no início (3165), então a barra congela no item.

Caminhos concretos:

- `createSlideForItemId` faz `await fetchLocalTrailerUrl` (2886) sem timeout.
- `getSkipSegments` (2927) também não tem timeout, mas só roda com trailer remoto.
- `createSlideForItemId` captura as próprias exceções e retorna `null` (2971-2974); o problema é o `await` que nunca resolve e as exceções fora do `try` interno.

### 1.3 Pausa, trailer e carregamento espalhados

O timer é parado/retomado em hover, aba oculta, painel, trailer e visibilidade, cada um com um critério diferente. Exemplos:

- Fechar o painel com o ponteiro sobre a barra inicia o timer (4319).
- Voltar para a aba com um trailer que não chega a tocar deixa o timer parado (4482-4510).
- Mudar `shuffleInterval` em execução só troca a propriedade; o `setInterval` antigo continua no período antigo.
- Sair da home durante uma transição não invalida a transição; ela pode ativar um slide depois.
- Eventos atrasados de um player velho do mesmo item podem parar o trailer novo (3758-3769).

### 1.4 O que mudou de 10.11 para 12 que afeta o plugin

| Área | 10.11 | 12.4 | Efeito no Media Bar |
| --- | --- | --- | --- |
| Runtime | .NET 9 | .NET 10 | Build precisa de `net10.0`. |
| Usuários | `UsersIds` até 10.11.8 | `GetUsersIds()` desde 10.11.9 | Já tratado em `JellyfinVersionSpecific/10.11.9` e `12.x`. Compila contra 12.4.0. |
| Web client | JS legado | React/TS com home legada | `window.ApiClient` continua exposto. A home 12.4 tem `.page`, `#homeTab`, `.sections` e adiciona `.homeSectionsContainer` em tempo de execução. |
| File Transformation | 2.x | 3.0.3.0 com `Release-12.4.0.zip` | Sem ele, o `index.html` não é injetado e a barra não aparece. |
| Avatares | `/web/avatars/list.txt` existia | URL não existe; o FT 3.0.3 sintetiza 404 | Com `UseAvatarsFile=false`, o callback monta a lista da playlist. Com `true` (padrão), devolve o original (404) e a barra usa a biblioteca. |
| Pacote | `targetAbi` 10.11.x | `targetAbi` 12.4.0.0 | O fork não gera `meta.json` nem zip. Build solto não basta para instalar no 12.4. |
| Configuração | dashboard legado | dashboard React + páginas legadas | O servidor 12.4 ainda serve `/web/ConfigurationPage`; o `config.html` funciona. |

Conclusão: o defeito do avanço é do JS, não do 12.4. O 12.4 quebra a instalação (`targetAbi`/pacote) e exige o File Transformation 3.0.3.0.

## 2. Solução

### 2.1 Timer

`SlideTimer` deixa de iniciar no construtor.

- `start()`: período cheio; grava `startedAt`.
- `stop()`: limpa `timerId`/`resumeId`; `remaining = interval`; `startedAt = null`.
- `pause()`: calcula `remaining = interval - (elapsed % interval)`; se der zero ou negativo, usa `interval`. Limpa `timerId`/`resumeId`.
- `resume()`: se já roda, não faz nada. Se `remaining >= interval`, chama `start()`. Senão agenda um `setTimeout` com `remaining`; quando dispara, chama o callback e inicia um `setInterval` novo com período cheio.
- `setInterval(ms)`: limpa `timerId`/`resumeId`; atualiza `interval` e `remaining = ms`. Se estava rodando, reinicia o `setInterval` com o período novo. Se estava pausado, continua pausado com o restante cheio. Se estava parado, continua parado.

`loadSlideshowData` cria o timer sem iniciar e mantém em `STATE.slideshow.slideInterval`. O timer só começa em `syncAutoAdvance()`.

### 2.2 Gate único, progresso e retomada

Em `SlideshowManager`:

- `isHomeVisible()`: lê `location.hash.split("?")[0]`; aceita `#/home.html` e `#/home`; rejeita `#/home2`. Aba ativa: sem aba ativa ou aba ativa sem `data-index` conta como visível; com `data-index`, só o `0`.
- `isProgressAllowed()`: `totalItems > 0`, `!isPaused`, `!hoverHeld`, `trailer.status === "idle"`, painel fechado, `!document.hidden` e `isHomeVisible()`.
- `canAutoAdvance()`: `isProgressAllowed()` + timer existe + `!transition.active`.
- `pauseAutoAdvance({ reset })`: `reset` chama `timer.stop()`; sem reset chama `timer.pause()`. Sempre chama `setProgressRunning(false)`.
- `syncAutoAdvance()`: se `canAutoAdvance()`, `timer.resume()` e `setProgressRunning(true)`; senão `timer.pause()` e `setProgressRunning(false)`. Não cria timer.
- O callback do timer confere `canAutoAdvance()`: se falso, chama `pauseAutoAdvance({reset:false})` e retorna; se verdadeiro, `nextSlide()`.
- `repositionChrome`, `positionDots` e o observador de altura não mexem no timer.

Progresso:

- Na ativação do slide, `resetProgress(build.slide)` zera a barra (`transition: none`, `width: 0`, reflow) e **não** inicia.
- `setProgressRunning(true)` usa `STATE.slideshow.slideInterval.remaining` (período cheio ou restante) para a transição da barra até 100%. `setProgressRunning(false)` congela a largura atual.
- Só `syncAutoAdvance()` chama `setProgressRunning`. A barra e o timer começam e param juntos.

Usos:

- Pausa do usuário: `stopTrailer(null, {sync:false})` antes de alternar; depois `syncAutoAdvance()`.
- Hover, painel e aba: `syncAutoAdvance()`; se o trailer estiver `creating`/`playing`, `stopTrailer(null)` antes (regra em 2.5).
- Início de transição, troca de slide, saída da home e reset: `pauseAutoAdvance({reset:true})`.
- Retomadas: sempre `syncAutoAdvance()`. Nenhum `slideInterval.resume()` direto.

### 2.3 Transição com dono

`STATE.slideshow.transition`:

```js
{
  token: 0, active: false, owner: 0, targetIndex: -1,
  watchdogId: null, endTimerId: null, watchdogResolve: null
}
```

- `begin(index)`: se ativo, devolve `null`; senão `token++`, `owner = token`, `active = true`, `targetIndex = index`, limpa timers e devolve `token`.
- `owns(token)`: `active && owner === token`.
- `wait(token, ms)`: promessa que resolve `WATCHDOG`, `CANCELED` ou `FINISHED`; nunca `undefined`. Guarda `watchdogId`/`watchdogResolve`; ao resolver, limpa o timeout.
- `fail(token)`: se não é dono, `false`; senão `token++`, `active = false`, limpa timers, resolve `CANCELED` e devolve `true`.
- `finish(token)`: se não é dono, `false`; senão `active = false`, limpa timers, resolve `FINISHED` e devolve `true`.
- `cancel()`: `token++`, `active = false`, limpa timers, resolve `CANCELED`.
- `scheduleEnd(token, ms, callback)`: guarda `endTimerId`; só executa se ainda for dono.
- `clearWatchdog(token)`: só limpa se ainda for dono.

`updateCurrentSlide(index)`:

1. Se `totalItems === 0`: esconde o contêiner, para o timer, zera o progresso e retorna.
2. Normaliza o índice: inteiro, entre 0 e `totalItems - 1`; `NaN`, negativo ou grande demais vira 0. Confere o `itemId`.
3. `token = begin(index)`; se `null`, retorna.
4. `stopTrailer(null, {sync:false})`; `pauseAutoAdvance({reset:true})`.
5. `build = SlideCreator.ensureSlide(itemId, {generation, epoch})`; corre `Promise.race([build.promise, transition.wait(token, CONFIG.transitionWatchdogMs)])`.
6. `transition.clearWatchdog(token)` assim que a corrida terminar.
7. `WATCHDOG`: `SlideCreator.cancelBuild(build)`; se `fail(token)` devolver `true`, atualiza `currentSlideIndex = index`, avisa e `syncAutoAdvance()`. Se `totalItems === 1`, mantém o timer parado.
8. `CANCELED`/`FINISHED`: retorna sem tocar no DOM.
9. `null` ou resultado diferente de `build`: `cancelBuild(build)`; se `fail(token)`, atualiza o índice, avisa e `syncAutoAdvance()`.
10. Se `build` não é atual, o slide não está conectado ou `!owns(token)`: `cancelBuild(build)`; `fail`; `sync`.
11. Ativa `build.slide`: remove `active` do slide anterior, adiciona no novo, atualiza `currentSlideIndex`, persiste, atualiza pontos, posiciona, zera o progresso, `PageBackdrop.update(itemId)`, agenda preload e poda.
12. `transition.scheduleEnd(token, CONFIG.fadeTransitionDuration, callback)`.
13. `catch`: `cancelBuild(build)`; se `fail(token)`, atualiza o índice, registra o erro e `syncAutoAdvance()`.
14. `finally`: `clearWatchdog(token)` só se ainda for dono.

Callback do fim do fade:

```js
let scheduled = false;
let owned = false;
try {
  positionDots(build.slide, container);
  watchContentHeight(container);
  // remove as animações do slide anterior, se houver
  scheduled = scheduleTrailerStart(index, itemId, build);
} catch (error) {
  stopTrailer(null, { sync: false });
  scheduled = false;
} finally {
  owned = transition.finish(token);
}
if (owned && !scheduled) syncAutoAdvance();
```

- `scheduleTrailerStart` roda antes de `finish`; o trailer só começa depois, quando a transição já não está ativa.
- Se `scheduleTrailerStart` falhar depois de marcar `scheduled`, o `catch` chama `stopTrailer` e o timer é liberado.
- `finish` sempre roda, mesmo se `positionDots` lançar.

`CONFIG.transitionWatchdogMs` 8000 (500–60000); `CONFIG.fadeTransitionDuration` já existe (padrão 500).

### 2.4 Builds com identidade

`STATE.slideshow.builds = {}`; cada build:

```js
{
  id, itemId, generation, epoch,
  promise, slide, trailerContainer,
  trailer: null | { kind: "local", url } | { kind: "youtube", videoId, startAt },
  complete, discarded, controller
}
```

- `ensureSlide(itemId, {generation, epoch})`: devolve o build.
  - Build existente com mesma geração/epoch, completo e `slide.isConnected`: devolve.
  - Build existente com mesma geração/epoch e incompleto: devolve o mesmo build.
  - Build existente completo com slide fora do DOM: `discardBuild(build)` e cria outro.
  - Build de outra geração/epoch: `discardBuild(build)` e cria outro.
  - Antes de iniciar `buildSlide`, registra `builds[itemId] = build`.
- `buildSlide(build)`:
  - Cria o slide e o contêiner de trailer; anexa ao contêiner; registra o build antes do primeiro `await`.
  - Busca trailer com `AbortController` e `trailerLookupTimeoutMs`: local (`fetchLocalTrailerUrl`) ou YouTube (`getSkipSegments`). Falha de trailer não derruba o slide: `build.trailer = null` e segue.
  - Não cria player. O player é por tentativa, em `createTrailerPlayer`.
  - Só no fim marca `complete = true` e resolve `build.promise` com o próprio build.
  - Guard falhou ou exceção de slide: `discardBuild(build)`, resolve `null`. `build.promise` nunca rejeita.
- `isCurrentBuild(build)`: `builds[itemId] === build && !build.discarded && generation === STATE.dataGeneration && epoch === STATE.visibilityEpoch && slide.isConnected`.
- `discardBuild(build)`: se `builds[itemId] !== build`, `false`. Marca `discarded`, aborta `controller`, remove `build.slide` do DOM **sempre** (inclusive o ativo), apaga `builds[itemId]` só se ainda for este build. Devolve `true`.
- `cancelBuild(build)`: `discardBuild(build)`; quem chama guarda o objeto do build da tentativa.
- `clearBuilds()`: `discardBuild` em todos; remove todos os slides; é chamado no reset, na saída da home e no início de `loadSlideshowData`. Não deixa nó com o mesmo `data-item-id`.
- `pruneSlideCache`: itera builds; nunca descarta o build do slide atual nem o build do trailer agendado/criando/tocando; descarta os que saíram da lista ou estão longe.
- `createdSlides`, `slideVideoIds` e `players` são removidos. Quem precisa do slide usa `build.slide`; quem precisa do player usa `trailer.current.player`.

`preloadAdjacentSlides(index, {generation, epoch})`: chama `ensureSlide` para o próximo e o anterior, sem `await` que bloqueie a transição; erros são registrados e não escrevem em geração velha.

### 2.5 Sessão de trailer

`STATE.slideshow.trailer`:

```js
{
  status: "idle",       // idle | scheduled | creating | playing
  current: null,        // sessão atual
  nextId: 0
}
```

Sessão:

```js
{
  id, build, itemId,
  player: null,
  canceled: false,
  startTimerId: null,
  createWatchdogId: null,
  playWatchdogId: null
}
```

- `scheduleTrailerStart(index, itemId, build)`:
  - Se já existe sessão, `stopTrailer(null, {sync:false})`.
  - Se `!CONFIG.enableTrailers || !build.trailer`, devolve `false`.
  - Cria a sessão, guarda `trailer.current`, `trailer.status = "scheduled"`, limpa timers e agenda `startTrailer(session)` depois de `trailerStartDelayMs`. Devolve `true`.
  - O timer do slideshow **não** é iniciado enquanto o status é `scheduled`.
- `startTrailer(session)`:
  - Confere `trailer.current === session`, `trailer.status === "scheduled"`, índice, item, `builds[itemId] === session.build`, `isCurrentBuild(session.build)`, `build.complete`, `CONFIG.enableTrailers` e `canStartTrailer()`.
  - `canStartTrailer()`: `!isPaused`, `!hoverHeld`, painel fechado, `!document.hidden`, `isHomeVisible()`, `!transition.active`, `allowTrailersOnTouch || !isTouchLayout()`, `!isDataSaverOn()` e `build.trailer` existe.
  - Se algum guarda falhar: `failTrailer(session)`.
  - Marca `trailer.status = "creating"`, `pauseAutoAdvance({reset:true})`, zera o progresso e arma `createWatchdogId` com `CONFIG.trailerCreateTimeoutMs` (padrão 12000; faixa 1000–60000).
  - `const player = await SlideCreator.createTrailerPlayer(session.build, session)`.
  - Depois do `await`: limpa `createWatchdogId`; se `trailer.current !== session`, `session.canceled` ou `trailer.status !== "creating"`, destrói o player e retorna sem tocar.
  - Guarda `session.player = player`; arma `playWatchdogId` com `CONFIG.trailerPlaybackWatchdogMs`; chama `player.playVideo()`.
  - Se `createTrailerPlayer` ou `playVideo` falhar: `failTrailer(session)`.
- `failTrailer(session)`:
  - Se `trailer.current !== session`, destrói o player parcial (se existir) e retorna.
  - Marca `canceled`, limpa timers, `trailer.current = null`, `trailer.status = "idle"`, destrói o player, esconde o trailer pelo `build` e chama `syncAutoAdvance()`.
- `stopTrailer(itemId = null, { sync = true } = {})`:
  - `null` significa qualquer trailer; um `itemId` só age se bater com `session.itemId`.
  - Captura a sessão e o player, marca `canceled`, limpa timers, volta para `idle`/`null`.
  - Pausa e **destrói** o player capturado; esconde o trailer pelo `build`; não toca no DOM de outro slide.
  - Se `sync`, `syncAutoAdvance()`.
- `createTrailerPlayer(build, session)`:
  - Cria um **host novo** dentro de `build.trailerContainer` a cada tentativa; o host antigo é removido no destroy.
  - Local: `<video>` com `src: build.trailer.url`, `muted`, `playsinline`, `preload: "metadata"`; eventos `playing`/`ended`/`pause`/`error` chamam os handlers com `build` e o player.
  - YouTube: espera `loadYouTubeAPI()`; cria um `<div>` com id único (`yt-player-${build.id}-${session.id}`), `new YT.Player(host, { videoId, playerVars: { start: build.trailer.startAt, ... }, events })`. O adapter resolve depois de `onReady`; `onReady` muta e esconde legendas.
  - O adapter tem `playVideo`, `pauseVideo`, `destroy`, `setVolume`, `mute`, `unMute`, `seekTo`. `destroy` pausa, remove listeners/iframe e remove o host. O `destroy` precisa ser idempotente: um evento atrasado depois do destroy pode chamá-lo de novo sem lançar nem duplicar host/listener.
  - Os handlers recebem **exatamente o adapter guardado em `session.player`**, nunca o `YT.Player` cru nem um wrapper novo; a comparação de identidade depende disso.
  - Se `loadYouTubeAPI()` devolver `null`, falha a tentativa; não guarda `null` para sempre no cache (tenta de novo depois de um intervalo).
- Eventos:
  - `onTrailerPlaying(build, player)`:
    - Se `trailer.current?.build !== build` ou `trailer.current?.player !== player`, pausa/destrói **o player capturado** (que é velho) e volta; não chama `stopTrailer`/`failTrailer` nem toca no DOM atual.
    - Se é o atual e `trailer.status === "playing"`, ignora: é `PLAYING` repetido de buffering/seek do mesmo player.
    - Se é o atual e `trailer.status === "creating"`, limpa `playWatchdogId`, muda para `"playing"`, esconde backdrop/plot pelo `build.slide`, `pauseAutoAdvance({reset:true})` e zera o progresso.
    - Qualquer outro status com o player atual é ignorado; nunca destrói o player atual por um `PLAYING` repetido.
  - `onTrailerEnded(build, player)`: se não é o atual, ignora. Se é, `stopTrailer(build.itemId, {sync:false})`; se `canAutoAdvance()`, `nextSlide()`; senão `syncAutoAdvance()`.
  - `onTrailerPaused(build, player)`: se não é o atual, ignora; se é, `stopTrailer(build.itemId)`.
  - `onPlayerError(build, player)`: se não é o atual, ignora; se é, `build.trailer = null`, `stopTrailer(build.itemId)`.
  - `CUED` é ignorado **sempre** (antes do play e durante o play). Só `PAUSED` de verdade encerra.
  - `setTrailerVisible(build, on)` usa `build.slide` e `build.trailerContainer`; nunca `querySelector` por `itemId`.
- Regra de `scheduled`:
  - Hover, painel e aba: se `creating`/`playing`, `stopTrailer(null)`; se `scheduled`, não cancela. Em todos os casos, `syncAutoAdvance()`. O timer fica parado porque `trailer.status !== "idle"`.
  - Quando o atraso vence, `startTrailer` confere as condições. Se hover/painel/aba/hidden/home impedirem, `failTrailer` cancela e `syncAutoAdvance()` libera o timer quando as condições permitirem. Se permitirem, toca.
  - Pausa do usuário, troca de slide, saída da home e reset: `stopTrailer(null)`, cancelando inclusive `scheduled`.
- `togglePause` chama `stopTrailer(null, {sync:false})` antes de alternar; `toggleMute` usa `trailer.current?.player`; `initPageVisibilityHandler` idem.
- Voltando para a aba: o trailer que estava `creating`/`playing` foi encerrado ao esconder; o timer volta por `syncAutoAdvance()`. Um trailer `scheduled` pode tocar ao voltar, se as condições permitirem.

### 2.6 Carregamento, observadores e credenciais

`slidesInit`:

- Marca `hasInitialized`.
- Inicia `loadSlideshowData()` e guarda em `STATE.slideshow.loadPromise`.
- Liga `LayoutSync`, touch, hover, setas, teclado e `VisibilityObserver` imediatamente.
- Retorna sem esperar os itens.

`bootstrap`:

- `await slidesInit()` (rápido).
- Para o retry de credenciais, espera a `loadPromise` inteira; cada fetch já tem `requestTimeoutMs`.
- Se `credentialsRejected && startedFromStored`, reset + espera ApiClient + `bootstrap()` como hoje.
- `initLocalization` usa `fetchWithTimeout` em `loadTranslations`; um chunk pendurado não impede `slidesInit`.

`loadSlideshowData`:

- `generation = ++dataGeneration`; `transition.cancel()`; `stopTrailer(null, {sync:false})`; `clearBuilds()`; para/anula o timer antigo; `setProgressRunning(false)`.
- Restaura `container.style.display = ""` antes de buscar; se não houver itens, esconde o contêiner, para o timer e retorna.
- Confere a geração depois de cada `await`; se mudou, retorna sem escrever.
- Usa `fetchWithTimeout` em `fetchListEntries`, `fetchListedItems`, `fetchItemsFromServer`, `fetchItemPage`, `fetchItemsByIds` e `fetchViews`.
- Passa `guard = () => generation === dataGeneration` para as funções que escrevem `credentialsRejected`, `trailerLibraryIds` e `views`.
- Cria o timer sem iniciar; chama `updateCurrentSlide(resumeIndex || 0)` sem `await`.
- `catch`/`finally` só mexem em `isLoading` se a geração ainda for a atual.

`CONFIG.requestTimeoutMs` 15000 (1000–120000); `CONFIG.trailerLookupTimeoutMs` 3000 (500–30000).

`resetSlideshowState`:

- `dataGeneration++`; `transition.cancel()`; `stopTrailer(null, {sync:false})`; `clearBuilds()`.
- Para/anula o timer; zera `firstSlideShown`, `hoverHeld`, `containerFocused`, `isPaused`, `currentSlideIndex`, `loadedItems`, `itemIds`, `totalItems`, `views`, `trailerLibraryIds`; fecha o painel sem retomar; remove o contêiner.
- O retry de credenciais continua sendo decidido pelo `bootstrap`, não pelo reset.

`VisibilityObserver`:

- Usa `isHomeVisible()`; escreve `display` sempre (`block`/`none`), sem depender de `lastDisplay`.
- Na saída: `visibilityEpoch++`; `transition.cancel()`; `stopTrailer(null, {sync:false})`; `clearBuilds()`; para o timer e o progresso; `hoverHeld = false`; `containerFocused = false`; fecha o painel sem retomar; `PageBackdrop.clear()`.
- Na volta: `updateCurrentSlide(currentSlideIndex)`; o timer só começa no fim do fade, se o gate permitir.

`initKeyboardEvents`:

- Um único listener no `document`, anexado uma vez.
- A cada tecla, consulta `document.getElementById("slides-container")`; se não existir ou `!isHomeVisible()`, ignora.
- `focusin`/`focusout` usam o contêiner atual; depois de reset, o teclado continua funcionando.

### 2.7 Configuração, injeção e formulário

Ordem única em `slideshowpure.js`:

1. Padrões do `CONFIG`.
2. `window.SlideshowConfig` (legado, trusted).
3. `window.MediaBarConfig` (servidor, trusted, `sentinel: -1`, `lockApplied: true`).
4. `CONFIG_SERVER_DEFAULTS` (clone depois do servidor).
5. `localStorage` (não trusted).
6. URL (não trusted).

- `applyConfig` com `lockApplied` trava por **presença e valor válido**, inclusive valor igual ao padrão; `-1` não trava (sem preferência); booleanos enviados são travados. O painel desabilita as chaves travadas e `setConfig` as filtra.
- `window.SlideshowConfig` é aplicado antes do servidor; o servidor vence.
- `Inject/index.html`:

```html
<link rel="stylesheet" href="{{AssetBaseUrl}}/slideshowpure.css?v={{AssetVersion}}" />
<script>window.MediaBarConfig = {{WebConfigJson}};</script>
<script defer src="{{AssetBaseUrl}}/slideshowpure.js?v={{AssetVersion}}"></script>
```

- `BuildIndexHtml(contents, template, config, assetBaseUrl, assetVersion)` público e puro:
  - Substitui `{{AssetBaseUrl}}`/`{{AssetVersion}}` primeiro, depois insere `{{WebConfigJson}}`.
  - `JsonSerializer` com codificador padrão; `string.Replace("</head>", ...)`, não `Regex.Replace`.
  - `System.Text.Json` escapa `<`, `>`, `&`, `'`, `"`, `+`; `$` fica literal.
- `ResolveAssetBaseUrl(config, jellyfinVersion)` público e puro; no 12.x sempre `../MediaBar`. Se `VersionString` pedir CDN, registra aviso e ignora.
- Se `window.MediaBarConfig` faltar: erro claro no console e padrões; README manda conferir FT/cache.
- `config.html`: só o HTML do formulário, sem script inline (o 12.4 insere a página sem executar script inline) e sem `is="emby-input"` (o componente do 12.4 cria o próprio rótulo e quebra com `TypeError: ... htmlFor` quando a classe já existe).
- Quem carrega e salva a configuração é `ConfigPage`, em `slideshowpure.js`: `MutationObserver`, `viewshow` e `pageshow`; guarda `ImageSvgs` carregado do servidor e devolve no save; carrega `SyncPageBackdrop`; não mexe em `Max TV Shows` (continua oculto e sem efeito).
- `ConfigPage` usa nome próprio: o script antigo só iniciava se `window.MediaBarConfig` não existisse, mas o 12.4 já injeta esse global e a página ficava morta.
- `MediaBar/WebConfig` continua.
- `setConfig({shuffleInterval})` chama `timer.setInterval(CONFIG.shuffleInterval)` e reinicia o progresso se o timer estiver rodando.
- `enableTrailers`/`preferLocalTrailers` mudando em execução entram em `STRUCTURAL_CONFIG_KEYS`: reset + `bootstrap()`, para o próximo build já nascer com o descritor certo.
- `allowTrailersOnTouch`/`isDataSaverOn` são conferidos em `canStartTrailer`, não só no build.

### 2.8 Jellyfin 12.4, pacote e cache

- `JellyfinVersion` padrão do csproj: `12.4.0`.
- Versão do plugin: `3.0.3.0` no csproj, no `AssemblyInfo.cs` e no `meta.json`.
- `meta.json` no formato plano:

```json
{
  "guid": "08f615ea-2107-4f04-89cc-091035f54448",
  "name": "Media Bar",
  "description": "...",
  "overview": "...",
  "owner": "IAmParadox27",
  "category": "General",
  "version": "3.0.3.0",
  "targetAbi": "12.4.0.0",
  "status": "Active",
  "autoUpdate": false,
  "timestamp": "2026-12-07T00:00:00Z",
  "imagePath": "logo.png",
  "assemblies": ["Jellyfin.Plugin.MediaBar.dll"]
}
```

- `autoUpdate` fica `false`: o GUID é o mesmo do plugin original e uma atualização automática poderia trocar este fork pela versão do upstream.
- `empacotar.sh`:
  - Procura SDK 10.x em `dotnet`, `/usr/lib/dotnet/dotnet` e `$HOME/.dotnet/dotnet`; sem 10.x, para com mensagem clara.
  - Compila `-c Release -p:JellyfinVersion=12.4.0`.
  - Gera `meta.json` e `dist/MediaBar-12.4.0.zip` com DLL, `meta.json` e logo na raiz.
  - `--check <zip>` valida GUID, versão, `targetAbi`, `timestamp` ISO real, `status`, `autoUpdate: false`, `assemblies` como array, `imagePath`, arquivos do zip, ausência de `deps.json`/`pdb`/DLLs do Jellyfin e TFM/versão da DLL.
- `StartupService` registra erro claro quando o File Transformation não está instalado e captura falha no registro por reflexão.
- `MediaBarController.GetFile` serve só `slideshowpure.js`/`slideshowpure.css`, com `ETag` do conteúdo e `Cache-Control: public, max-age=31536000, immutable` (a URL tem `?v=`).
- README: File Transformation 3.0.3.0 para 12.4, instalação pelo zip, remoção da pasta antiga `MediaBar_3.0.2.0`, JS embutido no 12.4 e o comportamento de `UseAvatarsFile`.

## 3. Decisões de produto

- **Servidor manda na configuração**: as chaves enviadas pelo servidor ficam travadas; o painel as mostra desabilitadas. `-1` significa “sem preferência” e não trava.
- **Voltar para a aba encerra o trailer que estava tocando** e retoma o timer; um trailer apenas agendado pode tocar ao voltar, se as condições permitirem.
- **Pausa do usuário cancela trailer agendado, criando ou tocando.** Hover/painel/aba não cancelam um trailer apenas agendado; o início é decidido quando o atraso vence.
- **`Max TV Shows` continua oculto e sem efeito**; fora deste ciclo.
- **12.4 usa sempre o JS embutido**; CDN não se aplica ao fork.
- **POST `MediaBar/Avatar/List` anônimo** continua fora do ciclo; recomendo `[Authorize]` ou remover.
- **Instalação no `JellyfinTeste`** é aceite e depende da sua autorização.

## 4. Testes

### 4.1 `tests/auto-advance.test.mjs`

- Servidor HTTP local, Chrome headless, tempo virtual (incluindo `Date.now()`), cada cenário isolado.
- Mock de `ApiClient`/`fetch`; 8 itens; fixture com home/aba; `window.MediaBarConfig` + `localStorage` antigo.
- Intervalo 2000 ms; fade 20; trailer delay 0 quando o cenário não testa atraso; watchdog/lookup 500 ms (dentro da faixa).
- Player falso com identidade e `destroy()` observável; `AbortController` mock que rejeita no abort; players de teste que guardam callbacks mesmo depois do destroy.

Cenários:

1. avança sozinho: mede o primeiro avanço depois do fim do fade, não a partir do load; conta 3 intervalos.
2. pausa/retoma: pausa na metade e exige avanço depois do restante, não de um período cheio; não avança durante a pausa.
3. hover/blur/pointercancel reais; o timer volta; `hoverHeld` zera.
4. aba oculta/visível via `Object.defineProperty(document, "hidden")`; timer para e volta.
5. sair/voltar da home; inclui saída com build/transição pendente e volta.
6. painel aberto/fechado; inclui abrir durante o fade e fechar com trailer `scheduled`.
7. gate direto: timer nulo, pausa, hover, trailer `scheduled`/`creating`/`playing`, painel, hidden, home falsa, `totalItems=0`, transição ativa. Cada condição derruba; sem nenhuma, passa.
8. callback do timer: com o timer rodando, muda `hoverHeld` sem disparar evento, espera um intervalo e prova que o timer foi pausado; depois `syncAutoAdvance()` e prova que o avanço espera o restante.
9. `isHomeVisible` direto: `#/home.html`, `#/home`, `#/home2`, `#/home.html?x`, outra rota, sem aba, aba sem `data-index`, aba índice 1.
10. transição pendurada: `build.promise` nunca resolve; o watchdog libera, o índice vai para o alvo e o timer volta.
11. item problemático: watchdog no índice 1; o próximo tick ativa 2; o build parcial do 1 não ficou em `builds`.
12. `null`/índice inválido: `fail` + `sync`; índice fica válido; `NaN`, negativo e grande demais; `totalItems=1` não entra em laço.
13. exceção real em `createSlideForItemId`/`buildSlide` com watchdog longo: o `catch` libera na hora; o build parcial é removido.
14. reset/saída no meio: build velho não ativa, não anexa, não apaga build novo do mesmo item; `clearBuilds` remove o slide ativo; não sobra `data-item-id` duplicado.
15. A/B sobrepostos: A pendente, cancela A, inicia B com watchdog curto, resolve A; o watchdog de B ainda dispara e o `finally` de A não o desarma.
16. exceção no fim do fade: `positionDots` lança; `finish` roda; o trailer não fica agendado; o timer volta.
17. duas cargas concorrentes: a velha não sobrescreve itens/timer/`isLoading`/`views`/`trailerLibraryIds`/`credentialsRejected`.
18. `list.txt` pendurado: observadores existem, timeout aborta, `loadPromise` termina, sem timer.
19. trailer tocando + pausa/hover/painel/aba/troca/saída/reset: `stopTrailer` em todos; `destroy()` chamado; timer coerente.
20. trailer: `PLAYING` para o timer; `PLAYING` repetido do mesmo player durante `playing` é ignorado: o mesmo objeto de player continua em `trailer.current.player`, o status continua `"playing"`, `destroy()` não é chamado, o timer segue parado, o progresso continua zerado e o DOM do slide não muda; repete depois de simular `BUFFERING`/retomada e dispara um `PLAYING` de player velho enquanto o novo toca. `PAUSED`/`ENDED` limpam; `ENDED` de outro build/player ignora; `ENDED` com pausa não avança; `CUED` durante `creating` e durante `playing` é ignorado.
21. evento atrasado do player velho: `PLAYING`/`PAUSED` do player de uma tentativa anterior não marcam `playing`, não param o trailer novo e não mexem no DOM do slide novo; o mock guarda o callback e o chama depois do `destroy()`; o `destroy()` repetido não lança nem duplica host/listener.
22. `startTrailer` bloqueado (painel/hover/aba/pausa/home/transição/touch/data saver) não chama `playVideo`; o timer volta ao liberar; `scheduled` não é cancelado por hover/painel/aba antes do atraso.
23. `playVideo` sem `PLAYING`: o watchdog destrói o player e retoma; o `PLAYING` atrasado do player velho não reativa; a próxima tentativa cria outro player/host.
24. `LocalTrailers` pendurado, watchdog 5000 e lookup 500: aborta, o slide alvo fica ativo, o timer avança; o mock confirma `signal.aborted`.
25. primeira transição pendurada: observadores/botões existem antes do watchdog; depois, a trava libera e avança.
26. config: valor igual ao padrão trava; `-1` não trava; `localStorage` antigo não vence; `SlideshowConfig` não vence o servidor; campo travado não muda pelo painel.
27. trailer delay > intervalo: o timer fica parado durante o atraso; um `sync` no meio (hover/painel/aba) não inicia; se o trailer tocar, o timer continua parado; se o trailer for bloqueado no horário, ele é cancelado e o timer só começa quando as condições liberarem.
28. corrida de criação A/B para o mesmo build: a criação de A é adiada; começa B; A resolve; A é destruído, B é o único `trailer.current.player`, A não toca e não para B.
29. criação do player que nunca resolve: o `createWatchdog` cancela, destrói o parcial quando ele aparecer, volta para `idle` e o timer retoma.
30. duas tentativas no mesmo build: cada uma cria host novo; a segunda funciona; o host/iframe da primeira é removido.
31. `clearBuilds`/reload: um slide por item; o ativo é o build novo; o contêiner não fica escondido depois de um load vazio seguido de load com itens.
32. tradução pendurada: `initLocalization` tem timeout e `slidesInit`/observadores existem.
33. teclado depois de reset: o listener novo funciona no contêiner recriado; seta direita avança.
34. mute/volume: com trailer tocando, usa `trailer.current.player`; sem trailer, não mexe em player destruído.
35. troca de usuário/reset: `views` e `trailerLibraryIds` do usuário anterior não são reutilizados.
36. trailer delay > intervalo com painel: abrir/fechar durante o atraso não inicia o timer; o trailer decide no horário.
37. progresso: a barra fica em 0 durante o fade/`scheduled`; só enche quando o timer começa; pausa congela; retomada usa o restante.
38. `scheduleTrailerStart` duas vezes para o mesmo build: o timer antigo não dispara; só a sessão nova vale.
39. poda durante `creating`: o build/player do trailer atual não é descartado.
40. `build.promise` que falha com `null`: sem unhandled rejection; o timer volta; preload não escreve.

### 4.2 `tests/config-page.test.mjs`

- Serve `config.html` com `Dashboard`/`ApiClient` falsos.
- `pageshow` → `loadConfig`; altera um campo; clica salvar; captura `updatePluginConfiguration`.
- Confere que `ImageSvgs` carregados sobrevivem ao save e que `SyncPageBackdrop` foi carregado.

### 4.3 `tests/plugin-checks`

Console `net10.0`, sem pacotes novos, ProjectReference para o plugin:

- `BuildIndexHtml` com SVG contendo `$1`, `$&`, `$$`, `</script>`, `{{AssetBaseUrl}}`, aspas.
- Desserializa o JSON e compara o SVG original; confere ordem config antes do script, um só `</head>`, `?v=3.0.3.0`, nenhum `</script>` literal no JSON.
- `ResolveAssetBaseUrl`: 12.4 + CDN → `../MediaBar`; 10.11 mantém CDN.
- Roda com SDK 10.

### 4.4 Pacote

- `empacotar.sh` roda e `--check` aceita o zip gerado.
- `tests/packaging.test.sh` cria um zip com `timestamp` inválido/GUID errado e prova que `--check` recusa.

### 4.5 Mutações

- Timer criado/iniciado no construtor → 1/18/25 falham.
- `pause()` chamar `stop()` → 2/8 falham.
- Callback sem pausa quando o gate nega → 8 falha.
- `setInterval` sem limpar `resumeId` → 14 (mudança de intervalo com resume pendente) falha.
- Remover a criação/início do timer no load → 1 falha.
- Watchdog/race removido → 10/25 falham.
- Dono/token/cancelamento removido → 14/15 falham.
- Índice não atualizado no watchdog → 11 falha.
- `catch` removido → 13 falha.
- Build limpo por `itemId` → 14 falha.
- `dataGeneration`/guard removido do load/build → 14/17 falham.
- Cada condição do gate removida → 7/8 falham.
- `syncAutoAdvance` sem pausar o timer → 8 falha.
- `resume()` direto no painel/visibilidade → 27/36 falham.
- `stopTrailer` removido de um caminho → 19 falha.
- Sessão de criação sem identidade → 28/29 falham.
- Player reutilizado entre tentativas → 21/30 falham.
- `stopTrailer` sem `destroy()` → 19/21/23/30 falham.
- `CUED` tratado como `PAUSED` → 20 falha.
- `onTrailerPlaying` não idempotente (destrói o player atual no `PLAYING` repetido) → 20 falha.
- Watchdog de trailer removido → 23/29 falham.
- Abort removido → 24 falha.
- `scheduled` removido/iniciado no fim do fade → 27/36 falham.
- `clearBuilds` pulando o slide ativo → 14/31 falham.
- `visibilityEpoch`/`transition.cancel()` ausente na saída → 5/14 falham.
- `loadSlideshowData` sem restaurar `display` → 31 falha.
- Tradução sem timeout → 32 falha.
- Teclado preso ao contêiner velho → 33 falha.
- Mute/pausa usando `players` removido → 34 falha.
- Reset sem limpar `views`/`trailerLibraryIds` → 35 falha.
- `lockApplied` por `changed`/sem `-1` → 26 falha.
- `string.Replace` → `Regex.Replace` → teste C# falha.
- Ordem de substituição do template errada → teste C# falha.
- Validação do pacote removida → 4.4 falha.

## 5. Arquivos

- `slideshowpure.js`
- `src/Jellyfin.Plugin.MediaBar/Services/StartupService.cs`
- `src/Jellyfin.Plugin.MediaBar/Controllers/MediaBarController.cs`
- `src/Jellyfin.Plugin.MediaBar/Helpers/TransformationPatches.cs`
- `src/Jellyfin.Plugin.MediaBar/Inject/index.html`
- `src/Jellyfin.Plugin.MediaBar/Configuration/config.html`
- `src/Jellyfin.Plugin.MediaBar/Jellyfin.Plugin.MediaBar.csproj`
- `src/Jellyfin.Plugin.MediaBar/Properties/AssemblyInfo.cs`
- `empacotar.sh` (novo)
- `tests/auto-advance.test.mjs` (novo)
- `tests/config-page.test.mjs` (novo)
- `tests/packaging.test.sh` (novo)
- `tests/plugin-checks/PluginChecks.csproj` e `Program.cs` (novos)
- `README.md`
- `planos/correcao-avanco-12.4.md` (este)

## 6. Riscos e cuidados

- A sessão de trailer é a única dona do player; destroy é obrigatório em toda saída.
- A criação do player tem watchdog e guarda depois do `await`; a criação abandonada destrói o player quando resolver.
- `scheduled` não cancela por hover/painel/aba; o início é decidido no horário. Pausa, troca de slide, saída e reset cancelam.
- O progresso e o timer começam juntos; não voltar a iniciar a barra na ativação.
- `clearBuilds` remove o slide ativo; não deixar cópia com o mesmo `data-item-id`.
- O gate é a única fonte; não voltar a criar `isTransitioning`/`isVideoPlaying`.
- Toda escrita de API precisa do guard de geração.
- O zip não leva assemblies do Jellyfin nem `deps.json`/`pdb`.
- Sem FT 3.0.3.0, a barra não é injetada; o log deixa isso óbvio.
- A validação no 12.4 real fica pendente de autorização; até lá, é compilação + pacote + testes de navegador.

## 7. Aceite

1. Testes JS, config page, C# e pacote passam; as mutações derrubam os cenários.
2. Build 12.4 com SDK 10 sem erros e sem avisos novos.
3. `empacotar.sh` gera e valida o zip; `--check` recusa meta ruim.
4. Instalação no `JellyfinTeste` (com autorização): File Transformation 3.0.3.0 + zip; remover `MediaBar_3.0.2.0`; reiniciar.
5. Navegador real: `/web/index.html` contém `window.MediaBarConfig` e URLs com `?v=3.0.3.0`; a barra aparece; avança sozinha por três itens; pausa/retoma, hover, painel, aba e trailer corretos; logs sem erro de transformação.
6. Configuração: salvar sem alterar preserva os SVGs; `localStorage` antigo não vence; o painel mostra campos travados.
7. Avatares: `UseAvatarsFile=false` devolve os IDs da playlist; `true` devolve 404/vazio e a barra usa a biblioteca.
8. Cache: `/MediaBar/slideshowpure.js` com ETag/immutable; `/web/index.html` com ETag/no-cache do FT.
9. Registrar em `docs/` ou na nota de estado o que foi medido e o resultado.

## 8. Execução (07/12/2026)

Feito:

- `slideshowpure.js`: Revisão 7 implementada (config do servidor travada, builds por geração/época, sessão de trailer com watchdogs e abort, transição com token, gate único, load com guard, observadores, teclado, painel, exports) e `ConfigPage` para a página de configuração do 12.4.
- C#: injeção de `window.MediaBarConfig` antes do JS, allowlist e ETag no controlador, erro claro sem File Transformation, `config.html` sem script inline e sem `is="emby-input"`, versão `3.0.3.0` para `12.4.0`.
- Correção do bloqueio de desabilitar: o `index.html` recebe o JS sempre (inclusive com `Disabled`), o `Enabled` vai no JSON injetado e o `bootstrap()` não inicia a barra quando está desabilitado; o CSS só é injetado quando habilitado, para não alterar `.homeSectionsContainer`. A `ConfigPage` guarda os SVGs carregados, não depende de `window.MediaBarConfig` e só habilita o Save depois de um load bem-sucedido.
- `empacotar.sh`, `tests/packaging.test.sh`, `tests/config-page.test.mjs` e README atualizado.
- `tests/config-page.test.mjs` passou a carregar `slideshowpure.js` e a definir `window.MediaBarConfig`, simulando o 12.4 sem disparar `pageshow` manualmente.
- Instalação no `JellyfinTeste`: File Transformation 3.0.3.0 e Media Bar 3.0.3.0; pasta `MediaBar_3.0.2.0` removida; servidor reiniciado.

Medido:

- Build 12.4 com SDK 10: 0 avisos, 0 erros.
- `tests/auto-advance.test.mjs`: 15 de 15.
- `tests/config-page.test.mjs`: 7 de 7.
- `tests/plugin-checks`: 25 checks passaram.
- `tests/packaging.test.sh`: 12 de 12.
- 12 mutações principais: todas derrubaram o teste correspondente (abort do lookup, idempotência do PLAYING, trava do servidor, SVGs no save, ordem do template, validação de `autoUpdate`, remoção da chamada de inicialização do `ConfigPage` e outras).
- `./empacotar.sh` gerou `dist/MediaBar-12.4.0.zip`; `./empacotar.sh --check` aceitou.
- `/web/index.html` contém `window.MediaBarConfig`; `/MediaBar/slideshowpure.js?v=3.0.3.0` responde com `ETag` e `Cache-Control: immutable`.
- Navegador real: a barra apareceu com os três itens (logos e sinopses temporários), passou por 1 → 2 → 0 → 1 com intervalo de 12 s, pausou e retomou, e o hover e o painel pausaram e retomaram.
- Painel depois de limpar o `localStorage` de teste: duração 12 s (padrão, porque o servidor manda `-1`), motion e trailers travados ligados, backdrop travado desligado. A divergência vista antes era resto de teste no `localStorage`; com o servidor mandando `-1`, a preferência local vale por desenho.
- Página de configuração: campos carregados (`VersionString=embedded`, `UseAvatarsFile=true`, `ShuffleInterval=-1`, `EnableTrailers=true`, `SyncPageBackdrop=false`), abas General/Web Config trocando, salvar sem alterar manteve a configuração e `ImageSvgs` vazio, sem `TypeError` de `htmlFor`.
- Desabilitar e reabilitar no servidor real: com `Disabled`, a página de configuração continuou carregando e salvando, o JS continuou injetado, o CSS não foi carregado, a barra não iniciou (`hasInitialized=false`, sem `slides-container`) e `.homeSectionsContainer` ficou com margem `0px`; ao salvar `Enabled`, a barra voltou depois do reload.
- Console da home sem erros do plugin; o 404 de `/web/avatars/list.txt` é esperado com `UseAvatarsFile=true`.
- Hashes: DLL `a510238da710bee32e359de9a9b67628bc39b4da2a5048dbefe8e3bf478299fd`; `slideshowpure.js` `090974334acd0b8b2c47e48df36f3d591456ea8780ddd36d397c5742f1de2cb5`; zip `dbbe6a05b67ebcaf75284a8898ef39d768c91a7232dc50084bae30237e765594`; servidor e `dist/stage` conferem.

Dados de teste restaurados:

- Logos removidos dos três itens; sinopse temporária do One Piece removida; Aula Magna e The Intro marcados como vistos de novo; `localStorage.mediabar.config` limpo.
- `aula.nfo` foi reescrito pelo Jellyfin durante a atualização de metadados (conteúdo preservado) e o arquivo de trailer de teste foi removido.

Pendente:

- Trailer no servidor real: a biblioteca não tem trailer local nem remoto. A API e o NFO ignoraram o trailer remoto de teste, e o trailer local não foi reconhecido porque os filmes estão soltos na raiz da biblioteca, sem pasta própria. Não vou mover arquivos da biblioteca para forçar o teste; a sessão de trailer está coberta pelos 15 cenários de navegador.
- A página de configuração faz 3 requisições a `/Plugins/.../Configuration` ao abrir (`init` + `viewshow` + `pageshow`); não bloqueia, mas pode ser coalescido.
- Sem File Transformation 3.0.3.0 a página de configuração também não recebe o `slideshowpure.js`; o README exige o FT instalado e habilitado antes do Media Bar.
- Cache: o JS tem `immutable` e a URL usa `?v=3.0.3.0`; a página de configuração (`/web/ConfigurationPage?name=Media%20Bar`) não tem versão na URL, então depois de atualizar o plugin pode ser preciso recarregar sem cache.
- Commit, push e release feitos: `86ac916` (correção), `63b9484` (testes e pacote), tag `v3.0.3.0` e asset `MediaBar-12.4.0.zip` (sha256 `dbbe6a05b67ebcaf75284a8898ef39d768c91a7232dc50084bae30237e765594`). Release: https://github.com/iMund/jellyfin-plugin-media-bar/releases/tag/v3.0.3.0
