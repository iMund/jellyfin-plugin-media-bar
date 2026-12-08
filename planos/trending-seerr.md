# Em alta no Media Bar (Seerr + TMDb)

Status: desenho para aprovação em 07/12/2026. Nada implementado, nada commitado.
Versão prevista: 3.1.0.0.

## 1. Objetivo

Mostrar na barra o que está em alta no momento, como a aba "Em alta" do Seerr, mas apenas com os títulos que existem na biblioteca do Jellyfin. Quem não está no servidor não aparece. A chave da API fica no servidor; a barra e os usuários comuns nunca a veem. A página de configuração do administrador recebe a chave para preencher o campo mascarado, como qualquer configuração de plugin do Jellyfin.

Não faz parte deste ciclo:

- botão de pedir título que não está no servidor;
- recomendação personalizada por usuário;
- integração direta com o TMDb sem o Seerr;
- mudança no player, no trailer ou no visual dos slides.

## 2. Resumo da pesquisa

### 2.1 Como o Seerr monta o "em alta"

O Seerr (antigo Jellyseerr/Overseerr) expõe:

- `GET /api/v1/discover/trending?page=1&mediaType=all&timeWindow=day|week`
- Autenticação por cabeçalho `X-Api-Key`, criada em Settings > General > API Key.
- Resposta `{ page, totalPages, totalResults, results[] }`, com 20 itens por página.
- Cada resultado tem `id` (ID do TMDb) e `mediaType` (`movie`, `tv`, `person` ou `collection`). Pessoas e coleções precisam ser descartadas.
- `mediaType=all` já vem intercalado entre filme e série, que é a ordem que a barra quer.
- O endpoint é o mesmo no Overseerr, Jellyseerr e Seerr. Versões antigas ignoram `mediaType`/`timeWindow` e devolvem o padrão (todos, dia), então o desenho continua compatível.

Fontes conferidas:

- Rota do Seerr: `server/routes/discover.ts:729-803` no repositório `seerr-team/seerr`.
- Contrato: `seerr-api.yml`, endpoint `/discover/trending`.
- Documentação da chave: https://docs.seerr.dev/using-seerr/settings/general
- Espelho do Overseerr: `sct/overseerr/overseerr-api.yml` (mesmo formato de resultado e `X-Api-Key`).

O Seerr já responde "o que está em alta" usando o TMDb. Não precisamos de uma segunda chave do TMDb nem de outro serviço.

### 2.2 O que o Jellyfin oferece para casar com a biblioteca

- A consulta de itens aceita `HasAnyProviderId`, um dicionário provedor → valor. Exemplo: `["Tmdb"] = "12345"`.
- O filtro é traduzido para uma consulta no banco por provedor e valor, não por título.
- `IsVirtualItem = false` e `ChannelId == Guid.Empty` separam item real de biblioteca de item de canal/sombra.
- `Policies.RequiresElevation` existe no Jellyfin 10.11 e no 12.4 e serve para deixar o teste/atualização manual só para administrador.

Fontes conferidas:

- `MediaBrowser.Controller/Entities/InternalItemsQuery.cs` (propriedade `HasAnyProviderId`).
- `Jellyfin.Server.Implementations/Item/BaseItemRepository.cs:2448-2462` (tradução do filtro).
- `MediaBrowser.Common/Api/Policies.cs` (`RequiresElevation`).

### 2.3 Projetos que já fazem algo parecido

| Projeto | O que faz | O que aproveitar | Por que não usar direto |
| --- | --- | --- | --- |
| `BORNIOS/JellyTrend` | Sincroniza o em alta do TMDb com a biblioteca, cria canais e uma fileira por usuário | Guarda o ID do TMDb como chave estável e revalida o GUID do item a cada uso; cache em arquivo; tarefa agendada; cliente HTTP com fábrica | É bem maior do que precisamos (canais, recomendações, banco, sombras). Duplicaria funções e aumentaria o risco |
| `Ender-events/jellyfin-spotlight-trending` | Pega o em alta do TMDb e publica no Media Bar via `avatars/list.txt` | Confirma que o caminho "TMDb + biblioteca + Media Bar" funciona; usa tarefa diária e fallback para a chave do provedor TMDb do Jellyfin | Plugin separado, 0 estrelas, exige Jellyfin 12.1+, usa a mesma rota `avatars/list.txt` (conflito com o nosso playlist) e não tem Seerr |
| `pincharo/jellyfin-trending-rows` | JavaScript que puxa o Top 10 do Trakt e cruza com o catálogo no navegador | Mostra o valor de um mapa de IDs para busca O(1); fallback por título e ano | Roda no navegador, com chave do Trakt no cliente, varre o catálogo inteiro a cada carga e não tem cache no servidor |
| `maxkhl/jellyfin-trending-plugin` | "Em alta" com dados de reprodução do próprio servidor | Ideia para uma fase 2 (o que o seu público assiste) | Não é o em alta global que você pediu |
| `marceljhuber/jellyfin-trending-movies-plugin` | Top 10 da biblioteca por popularidade/atividade | Nada além da ideia | Não consulta o mundo; é outro produto |

### 2.4 Decisão: não usar um plugin pronto

O `spotlight-trending` é o único que faz exatamente o recorte "TMDb → Media Bar", mas ele publica em `avatars/list.txt`, que é a mesma rota que o nosso plugin usa para playlist. Os dois brigariam pela transformação, e o nosso já tem teste e controle de versão. Além disso, ele não fala com o Seerr, exigiria uma chave do TMDb e tem manutenção desconhecida.

O `JellyTrend` tem as lições certas, mas é grande demais para uma função. Vamos aproveitar as lições, não o código.

## 3. Desenho

### 3.1 Fonte

O plugin fala com o Seerr pelo servidor:

- `GET {base}/api/v1/discover/trending?page=N&mediaType=all&timeWindow=day|week`
- Cabeçalho `X-Api-Key`.
- 3 páginas por padrão (até 60 candidatos), no máximo 5.
- Descarta `person` e `collection`.
- Deduplica por `(mediaType, id)` e mantém a ordem do Seerr.

### 3.2 Cache no servidor

- Um serviço único em memória guarda a última lista boa.
- Uma tarefa agendada atualiza a cada 3 horas e na inicialização do Jellyfin.
- Se a lista tem menos de 2 horas, a tarefa não chama o Seerr de novo; o botão de teste pode forçar.
- Se o Seerr falhar, a última lista boa continua valendo por até 24 horas. Depois disso, a barra volta ao comportamento atual em vez de mostrar coisa velha.
- A lista é gravada em `{DataPath}/MediaBar/trending.json` para sobreviver a restart e atualização do plugin. O arquivo tem só IDs do TMDb, tipo, GUID do item e datas; nenhuma chave.
- Um hash de `endereço + janela + páginas + chave` invalida o cache quando a fonte muda. O hash não guarda a chave, só o resumo; trocar a chave força uma atualização.

### 3.3 Casamento com a biblioteca

Para cada candidato:

- Consulta `ILibraryManager.GetItemList` com `HasAnyProviderId = ["Tmdb"] = id`, `IncludeItemTypes = Movie` ou `Series`, `IsVirtualItem = false`, `Limit = 10`.
- Aceita só item real (`ChannelId == Guid.Empty`) do tipo certo e com o mesmo ID do TMDb.
- Guarda o GUID atual.
- Se houver mais de um item com o mesmo ID, fica o primeiro; o GUID é deduplicado.
- Item sem ID do TMDb não entra no em alta; continua aparecendo no modo normal da barra.

Na leitura, o serviço revalida o GUID:

- `GetItemById`; se o item sumiu, mudou de tipo ou trocou o ID do TMDb, refaz a busca por ID do TMDb.
- Se não achar, descarta aquele item.
- Isso cobre varredura, reimportação e mudança de caminho, que trocam o GUID.

### 3.4 Fallback

Prioridade da barra:

1. Em alta, se ligado e se devolveu pelo menos um item com logo.
2. Playlist, se configurada.
3. Biblioteca, como hoje.

Se o em alta devolver zero itens, o Seerr estiver fora, a chave estiver errada ou o endpoint não existir (plugin antigo), a barra segue exatamente como hoje. Nada de barra vazia por causa da fonte nova.

### 3.5 Ordem, limites e itens vistos

- A ordem é a do Seerr/TMDb, não aleatória.
- O em alta **não passa pelo embaralhamento** (`SlideUtils.shuffleArray`) nem pela ordem de sessão (`applySessionOrder`). O ranking é a informação; reordenar esconde o topo. Começa sempre no primeiro item.
- A memória de posição da sessão continua valendo só para playlist e biblioteca. Quando a fonte é em alta, o índice de retomada é zerado e nada é gravado em `sessionStorage`; ao voltar para a home, o topo aparece de novo.
- Se a fonte cair para playlist/biblioteca no meio da sessão, a ordem de sessão antiga dessas fontes continua intacta; o em alta não a sobrescreve.
- O limite é o `Max Items` que já existe na configuração, aplicado depois do filtro de logo e preservando o topo do ranking.
- No em alta, itens sem logo são descartados.
- O em alta não esconde item já visto. "Em alta" é o que está bombando, mesmo que você já tenha assistido. Se depois você quiser esconder, vira uma opção separada.
- Não há botão de "pedir" nem item que não está no servidor. Só aparece o que existe.

## 4. Fluxo

```
Tarefa agendada (3 h) / botão de teste
        |
        v
Seerr /discover/trending (3 páginas)
        |
        v
descarta pessoa/coleção, deduplica, guarda ordem
        |
        v
busca cada ID do TMDb na biblioteca (HasAnyProviderId)
        |
        v
cache em memória + {DataPath}/MediaBar/trending.json
        |
        v
GET /MediaBar/Trending (autenticado) -> lista de GUIDs
        |
        v
barra busca os itens com o token do usuário (aplica parental e imagens)
        |
        v
mostra na ordem do em alta, sem embaralhar; se vazio, playlist; se vazio, biblioteca
```

## 5. O que muda em cada arquivo

### 5.1 `src/Jellyfin.Plugin.MediaBar/Configuration/PluginConfiguration.cs`

Novos campos:

| Campo | Tipo | Padrão | Regra |
| --- | --- | --- | --- |
| `TrendingEnabled` | bool | `false` | Liga a fonte |
| `TrendingUrl` | string | vazio | Endereço base do Seerr, sem `/api/v1` |
| `TrendingApiKey` | string | vazio | Chave do Seerr, só no servidor |
| `TrendingWindow` | string | `day` | `day` ou `week` |
| `TrendingPages` | int | `3` | 1 a 5 |

Funções puras para testar:

- `NormalizeTrendingBaseUrl`: aceita só `http`/`https`, sem usuário/senha na URL, sem query, sem fragmento, sem `..`; remove barra final e `/api/v1`; preserva subpasta; recusa o resto.
- `IsValidTrendingWindow`: `day`/`week`, sem diferenciar maiúsculas.
- `ClampTrendingPages`: 1 a 5.
- `TrendingSourceHash`: SHA-256 de `url + "|" + window + "|" + pages + "|" + key`; só o resumo vai para o cache.

### 5.2 `src/Jellyfin.Plugin.MediaBar/Services/SeerrClient.cs` (novo)

- `FetchTrendingAsync` com `IHttpClientFactory`, timeout de 5 s por página, `User-Agent` do plugin, `Accept: application/json`.
- Cabeçalho `X-Api-Key`; a chave nunca entra na URL.
- Lê até `pages` páginas, para quando `page >= totalPages`.
- Falha na página 1 = falha total; falha depois da página 1 = usa o que já veio e registra aviso.
- Detecta resposta HTML (proxy/login) e JSON inválido.
- Devolve candidatos + erro curto (`HTTP 401`, `timeout`, `resposta não é JSON`), sem corpo da resposta e sem chave.

### 5.3 `src/Jellyfin.Plugin.MediaBar/Services/TrendingService.cs` (novo)

- `ITrendingService` para o controller e os testes.
- `GetCurrent()` síncrono: lê o cache, valida GUIDs, devolve `{ enabled, updatedAt, items[] }`.
- `RefreshAsync(force, ct)`: busca no Seerr, casa com a biblioteca, grava o cache.
- `ProbeAsync` não é necessário; o botão usa o próprio `RefreshAsync(force: true)` e recebe os contadores.
- Se faltar URL/chave, devolve `configured: false` e não chama nada. O botão de teste funciona mesmo com o em alta desligado, para validar antes de ligar; ele salva a configuração antes de testar.
- A trava de concorrência impede duas atualizações ao mesmo tempo.

### 5.4 `src/Jellyfin.Plugin.MediaBar/Services/TrendingRefreshTask.cs` (novo)

- `IScheduledTask` com dois gatilhos: inicialização e intervalo de 3 horas.
- Na inicialização, se o cache em arquivo está fresco, não chama o Seerr.
- Não registra a chave nem o endereço no log; só contadores e código de erro.

### 5.5 `src/Jellyfin.Plugin.MediaBar/Controllers/MediaBarController.cs`

Dois endpoints novos:

- `GET MediaBar/Trending` com `[Authorize]`: devolve `{ enabled, updatedAt, items: [guid] }`, `Cache-Control: no-store`. Nunca devolve URL nem chave.
- `POST MediaBar/Trending/Refresh` com `[Authorize(Policy = Policies.RequiresElevation)]`: força a atualização e devolve `{ configured, reachable, candidates, matched, updatedAt, error }`.

A rota `GET MediaBar/{file}` continua igual; a rota literal `Trending` tem prioridade sobre o parâmetro.

### 5.6 `src/Jellyfin.Plugin.MediaBar/PluginServiceRegistrator.cs`

- Registra `ITrendingService`/`TrendingService` como singleton.
- Não registra a tarefa: o Jellyfin já descobre `IScheduledTask` e injeta as dependências (o `StartupService` atual funciona assim).

### 5.7 `slideshowpure.js`

- Novo `fetchTrendingItems`: chama `GET /MediaBar/Trending`; se vier lista, busca os itens por ID, reordena pela lista, filtra sem logo e corta em `maxItems`. Devolve `{ active, items }`, onde `active` diz se o em alta foi a fonte usada.
- Em `loadSlideshowData`, o em alta é tentado **antes** de `fetchListEntries`; se `active`, o `list.txt` nem é lido. Se não, segue o fluxo atual (`list.txt` → biblioteca → `applySessionOrder`).
- Se `active`, a lista já está na ordem final: não chama `applySessionOrder`, zera `STATE.slideshow.resumeIndex` e não grava a ordem de sessão.
- No `bootstrap`, a chamada entra no mesmo ponto em que hoje se decide entre lista e biblioteca; se o em alta falhar ou vier vazio, o fluxo atual continua sem erro na tela.
- Falha, 401, 404, HTML ou timeout: volta ao fluxo atual sem erro na tela.
- Página de configuração: carrega e salva os cinco campos do trending.
- O botão "Save and test connection" usa o mesmo payload do Save, mas espera o `updatePluginConfiguration` terminar antes de chamar o endpoint; não dispara o recarregamento do Dashboard no meio do teste.
- A chave fica no campo `type=password`; a barra e os usuários comuns não a recebem. Ela não é escrita em `window.MediaBarConfig`, localStorage ou log.

### 5.8 `src/Jellyfin.Plugin.MediaBar/Configuration/config.html`

Nova aba "Trending", separada de General e Web Config:

```
[ General Settings ] [ Web Config Settings ] [ Trending ]

Trending
[x] Show trending titles
    Uses the Seerr trending list and shows only titles that exist in your library.
    When it finds nothing, the bar falls back to the playlist or the library.

Seerr address:  [ http://seerr:5055                  ]
    Base address, without /api/v1. Use the address the Jellyfin server can reach.

API key:        [ ••••••••••••••••••••••••••••••••   ]
    Seerr > Settings > General > API Key. Stored on the server. The bar and non-admin users never see it; this admin page shows it masked.

Period:         [ Today v ]     Pages to scan: [ 3 ]
    Each page has up to 20 titles. More pages find more matches but take longer.

[ Save and test connection ]
Connected. 47 trending titles, 5 in your library.
```

O botão salva primeiro e só testa se o save deu certo. Assim o teste usa exatamente o que ficou gravado, e não um formulário pela metade.

O texto final é em inglês, como o resto da página. Nada de emoji.

Mockup visual: `planos/mockup-trending.html` (aberto no painel de revisão). É só layout; nada foi alterado no plugin.

### 5.9 Versão e pacote

- `Jellyfin.Plugin.MediaBar.csproj`, `AssemblyInfo.cs`, `empacotar.sh`, README e testes de versão para `3.1.0.0`.
- `dist/MediaBar-12.4.0.zip` novo, com o mesmo processo e validação de hoje.
- README ganha uma seção "Trending (optional)" com os passos e o aviso de que a chave fica no servidor.

## 6. Casos de erro

| Caso | O que acontece | O que o dono vê |
| --- | --- | --- |
| Em alta desligado | Nenhuma chamada automática ao Seerr; fluxo atual. O botão de teste ainda funciona e salva | Barra normal |
| URL vazia ou inválida | `configured: false`; log de aviso uma vez | Barra normal; botão diz "configure first" |
| Chave vazia | `configured: false`; sem chamada | Barra normal |
| Seerr fora / DNS errado | Erro `sem conexão`; cache antigo continua | Barra normal; botão diz o erro |
| HTTP 401 | Erro `HTTP 401`; cache antigo continua | Botão pede para conferir a chave |
| HTTP 500 | Erro `HTTP 500`; cache antigo continua | Botão mostra o código |
| Resposta HTML (proxy/login) | Erro `resposta não é JSON` | Botão mostra o erro |
| Timeout | Erro `timeout`; cache antigo continua | Botão mostra o erro |
| Lista vazia | Cache com zero itens; barra cai na playlist/biblioteca | Barra normal |
| Nenhum título da lista está na biblioteca | Zero itens; barra cai na playlist/biblioteca | Barra normal |
| Item da lista sem logo | Descartado; se sobrar zero, fallback | Barra normal |
| Item da biblioteca sem ID do TMDb | Não entra no em alta; continua no modo normal | Barra normal |
| GUID do item mudou (varredura) | Rebusca por ID do TMDb; se não achar, descarta | Barra normal |
| Seerr responde com pessoa/coleção | Descartado | Nada |
| Duas páginas com o mesmo título | Deduplicado | Nada |
| Plugin antigo sem o endpoint | 404; fallback | Barra normal |
| Usuário sem permissão para um item | O `/Items` com o token do usuário não devolve; não aparece | Barra normal |
| Reinício do Jellyfin | Cache em arquivo evita espera; tarefa atualiza | Barra normal |
| Atualização do plugin | Cache fica em `{DataPath}/MediaBar`, não na pasta do plugin | Barra normal |
| Falha ao gravar o cache | Mantém a lista em memória e registra aviso; tenta de novo na próxima | Barra normal |

## 7. Testes (escritos antes do código)

Linha de base atual: 77 verificações passando (39 C#, 15 da barra, 11 da configuração e 12 do pacote). Nenhum teste existente muda de comportamento; os novos entram ao lado.

### 7.1 C# (`tests/plugin-checks/Program.cs`)

Funções puras:

1. `NormalizeTrendingBaseUrl` aceita `http`/`https`, com e sem barra, com subpasta e com `/api/v1` no fim.
2. Recusa `ftp:`, `file:`, `javascript:`, usuário/senha na URL, query, fragmento, `..`, vazio e texto solto.
3. `IsValidTrendingWindow` aceita `day`, `week`, `DAY`; recusa o resto.
4. `ClampTrendingPages` corrige 0, 1, 3, 5, 6.
5. `TrendingUrlBuilder` monta a URL com subpasta, sem barra dupla, com `page` e `timeWindow`, e sem a chave.
6. `SeerrTrendingParser` lê filme, série, pessoa e coleção; devolve só filme/série, na ordem, sem duplicata e sem item inválido.
7. `SeerrTrendingParser` com JSON inválido, `results` ausente e corpo HTML devolve erro curto, sem exceção.
8. `SeerrClient` com `HttpMessageHandler` falso: 200 JSON, 401, 500, HTML e cancelamento; confere `X-Api-Key` no cabeçalho e ausência da chave na URL.
9. `TrendingMatcher` com resolvedor falso: mapeia na ordem, pula ausente, deduplica GUID e corta no limite.
10. `TrendingCachePolicy`: fresco (1 h) serve; velho (6 h) serve; expirado (25 h) não serve; hash diferente não serve; trocar a chave muda o hash.
11. `TrendingResponse` serializado não contém `Url`, `ApiKey` nem a chave.
12. `GetTrending` tem `[Authorize]`; `RefreshTrending` tem `[Authorize(Policy = RequiresElevation)]`.
13. `TrendingRefreshTask.GetDefaultTriggers` devolve inicialização e intervalo de 3 horas.
14. A rota `GetFile` continua respondendo; no teste real, `/MediaBar/Trending` não cai no `{file}`.

### 7.2 Barra (`tests/auto-advance.test.mjs` ou novo `tests/trending.test.mjs`)

1. Em alta devolve IDs 3, 1, 2: a barra mostra nessa ordem.
2. Em alta vazio: usa a biblioteca.
3. Em alta com 500: usa a biblioteca.
4. Em alta com 404: usa a biblioteca.
5. Em alta com item sem logo: descarta e usa a biblioteca se sobrar zero.
6. Em alta desligado (`enabled:false`): usa a biblioteca.
7. Em alta com itens e playlist configurada: em alta vence.
8. Em alta vazio e playlist configurada: playlist vence.
9. Em alta com mais itens que `maxItems`: corta no limite.
10. Em alta com item que o `/Items` não devolve: pula e mantém os outros.
11. Em alta com `rememberOrderForSession` ligado: a ordem continua a do Seerr e o primeiro slide é o primeiro do ranking; `sessionStorage` não ganha a chave do em alta.
12. Em alta e depois playlist na mesma sessão: a playlist usa a ordem de sessão dela; a do em alta não contaminou.
13. Biblioteca com `rememberOrderForSession` ligado continua retomando de onde parou, como hoje.

### 7.3 Página de configuração (`tests/config-page.test.mjs`)

1. Carrega os cinco campos do trending.
2. Salva os cinco campos no payload.
3. Chave fica em campo `type=password` e não aparece em `window.MediaBarConfig`.
4. Botão de teste salva antes de chamar o endpoint; se o save falhar, não testa.
5. Botão de teste com sucesso mostra "20 trending, 5 in your library".
6. Botão de teste com `reachable:false` mostra o erro.
7. Botão de teste com exceção mostra falha genérica, sem stack.
8. Botão de teste não vaza a chave no texto.
9. Botão fica desabilitado antes do load e durante o teste, e volta ao fim.

### 7.4 Pacote (`tests/packaging.test.sh`)

1. Versão `3.1.0.0` no zip e no `meta.json`.
2. Só DLL, `meta.json` e `logo.png`.
3. `targetAbi 12.4.0.0`, `autoUpdate: false`.
4. Build 12.4 e 10.11 com 0 avisos e 0 erros.

### 7.5 Teste real

- Servidor Seerr falso local (HTTP simples) com lista fixa de filmes/séries, pessoa e coleção.
- `JellyfinTeste` com a 3.1.0.0 e a URL apontando para o falso; conferir:
  - injeção da barra;
  - `GET /MediaBar/Trending` autenticado devolve só os GUIDs da biblioteca;
  - anônimo devolve 401;
  - `POST /MediaBar/Trending/Refresh` anônimo devolve 401;
  - admin devolve contadores;
  - ordem na barra;
  - fallback com o falso desligado;
  - logs sem a chave.
- Produção só depois do teste local e com a chave digitada por você na página de configuração.

## 8. Mutações que os testes precisam pegar

1. Tirar `[Authorize]` do `GetTrending`: o teste de reflexão falha.
2. Trocar `RequiresElevation` por `[Authorize]` simples no refresh: o teste de reflexão falha.
3. Aceitar `file://` ou `ftp://` na URL: o teste de URL falha.
4. Colocar a chave na query string: o teste do construtor de URL falha.
5. Aceitar `person`/`collection`: o teste do parser falha.
6. Perder a ordem do Seerr: o teste da barra falha.
7. Passar o em alta por `applySessionOrder`/`shuffleArray`: o teste 11 da barra falha.
8. Não deduplicar: o teste do matcher falha.
9. Ignorar o hash da fonte: o teste de cache falha.
10. Nunca expirar o cache: o teste de 25 h falha.
11. Não revalidar GUID: o teste de item removido falha.
12. Não filtrar logo: o teste da barra falha.
13. Não cair para a biblioteca com lista vazia: o teste de fallback falha.
14. Não salvar os campos novos: o teste da configuração falha.
15. Devolver URL/chave no JSON: o teste de serialização falha.
16. Tarefa sem intervalo: o teste do gatilho falha.

## 9. Segurança

- A chave existe na configuração do plugin e no cabeçalho `X-Api-Key`. A página de configuração do administrador recebe a chave para preencher o campo mascarado, como qualquer plugin do Jellyfin. Fora dela, não vai para o HTML da home, `window.MediaBarConfig`, localStorage, URL, cache ou log.
- O botão de teste e a atualização forçada são só para administrador.
- A leitura da lista é autenticada e devolve só GUIDs; a visibilidade de cada item é aplicada quando o navegador busca os itens com o token do usuário.
- A URL é validada; nada de `file:`, `ftp:`, credenciais embutidas, query ou fragmento. O administrador já pode instalar plugin, então não há ganho em bloquear IP privado; o Seerr é justamente da rede local.
- Timeout curto e limite de páginas evitam que um Seerr travado segure o Jellyfin.
- Resposta HTML/JSON inválido é tratada como falha, não como lista vazia silenciosa.
- O cache não tem segredo e fica na pasta de dados, que sobrevive a atualização do plugin.
- A barra continua usando o token do usuário para buscar os itens; controle parental e permissões continuam valendo.

## 10. Implantação

1. Implementar e rodar a suíte completa.
2. Testar no `JellyfinTeste` com o Seerr falso.
3. Testar no `JellyfinTeste` com o Seerr real, com a chave digitada por você.
4. Publicar a 3.1.0.0 (commit, tag, release) com o seu ok.
5. Produção: backup da 3.0.4.0, instalar a 3.1.0.0, configurar URL/chave na página, testar, recarregar a home com `Ctrl+Shift+R`.
6. Rollback: parar o container, devolver a pasta 3.0.4.0 do backup, iniciar.

## 11. Riscos e limites

- O container do Jellyfin precisa alcançar o Seerr. Se o Seerr estiver em outra rede Docker, usar o nome do serviço ou o IP do host; o botão de teste acusa.
- Só aparece título com ID do TMDb e logo. Biblioteca sem metadados do TMDb fica de fora do em alta, mas continua no modo normal.
- O filtro por usuário depende do `/Items` com o token do usuário; confirmar no teste real com um usuário com controle parental. Se o Jellyfin não filtrar a consulta por `Ids`, o servidor precisa filtrar antes de devolver.
- O em alta é global/regional do TMDb, não personalizado por usuário. É o que você pediu; a fase 2 pode ser "o que o seu público assiste".
- Se o Seerr ficar fora por mais de 24 horas, a barra volta ao modo normal em vez de mostrar lista velha.
- A chave fica em texto no XML de configuração do plugin, como em outros plugins do Jellyfin. Quem tem acesso de administrador ao servidor já pode ler a configuração.
- HTTPS com certificado autoassinado é recusado pelo cliente HTTP. Na rede local, usar HTTP; se usar HTTPS, o certificado precisa ser válido.
- A lista do Seerr pode ter título adulto; só entra se estiver na biblioteca e se o usuário puder vê-lo. O filtro do TMDb/Seerr continua valendo.
- Mudança de URL ou de janela invalida o cache; a próxima atualização (ou o botão) repopula.

## 12. O que preciso de você

1. Ok no layout da aba "Trending" acima.
2. O endereço do Seerr que o container do Jellyfin alcança (ex.: `http://seerr:5055` ou `http://192.168.3.251:5055`).
3. A chave você mesmo digita na página de configuração; eu não preciso vê-la. Para os testes automatizados uso um Seerr falso.
4. Se quiser `This week` como padrão em vez de `Today`, me diga; o padrão atual segue o Seerr.

## 13. Ordem de execução

1. Criar as assinaturas e os testes; rodar e ver falhar pelo motivo certo.
2. Implementar configuração, parser, cliente, matcher e cache.
3. Implementar endpoints e tarefa.
4. Implementar a barra e a página de configuração.
5. Rodar suíte, mutações, carga e revisão do diff.
6. Testar no `JellyfinTeste` com o falso e depois com o real.
7. Build 12.4 e 10.11, pacote, README, versão 3.1.0.0.
8. Relatório e, com o seu ok, commit/release/produção.

Carga: 10 a 15 execuções da suíte com a CPU ocupada de propósito; ao fim, conferir que não sobrou processo. Revisão: duas passadas independentes sobre o diff (encaixe no código e segurança); se o subagente não abrir por limite, registrar isso e fazer as duas passadas manuais. Commits: um de testes e um de código por mudança, cada um passando a suíte sozinho; nada de `git add -A`.

## 14. Fontes

- Seerr, rota do em alta: https://github.com/seerr-team/seerr/blob/develop/server/routes/discover.ts
- Seerr, contrato: https://github.com/seerr-team/seerr/blob/develop/seerr-api.yml
- Seerr, chave de API: https://docs.seerr.dev/using-seerr/settings/general
- Overseerr, contrato: https://github.com/sct/overseerr/blob/develop/overseerr-api.yml
- Jellyfin, consulta por provedor: https://github.com/jellyfin/jellyfin/blob/master/Jellyfin.Server.Implementations/Item/BaseItemRepository.cs
- Jellyfin, políticas: https://github.com/jellyfin/jellyfin/blob/master/MediaBrowser.Common/Api/Policies.cs
- JellyTrend: https://github.com/BORNIOS/JellyTrend
- Spotlight Trending: https://github.com/Ender-events/jellyfin-spotlight-trending
- Trending Rows: https://github.com/pincharo/jellyfin-trending-rows
- Trending local: https://github.com/maxkhl/jellyfin-trending-plugin

## 15. Resultado da execução (3.1.0.0)

Implementado e testado no `JellyfinTeste` (Jellyfin 12.4, plugin 3.1.0.0, Seerr falso em `127.0.0.1:5055`).

- Em alta global do Seerr com casamento por TMDb na biblioteca, sem botão de pedido, na ordem do Seerr e com prioridade sobre playlist e biblioteca.
- Visibilidade por usuário: `GET MediaBar/Trending` usa o usuário do token; `GetItemById<BaseItem>(id, user)` decide o que entra na resposta. Item oculto continua no cache global; item ausente sai. Validado com usuário restrito: admin recebeu 2 itens, restrito recebeu 0, cache manteve 2.
- `POST MediaBar/Trending/Refresh` exige administrador: restrito recebeu 403; admin recebeu 200 com `4 candidates, 2 matched`.
- Limites: corpo e resposta de 2 MB lidos em blocos (sem `Content-Length` também), 200 candidatos, 100 itens no cache e na resposta.
- Cliente HTTP sem seguir redirecionamento; chave recusada se tiver caractere de controle; URL recusa `%`, query, fragmento, credenciais e `..`.
- Tarefa agendada respeita `TrendingEnabled=false`; o botão de teste continua forçando.
- Cache em `{DataPath}/MediaBar/trending.json` com troca atômica; a chave não aparece no arquivo, só o hash da fonte.
- Painel Moonbase com todos os ids e `data-id` antigos, três abas, save bar e botão de teste; mensagens de erro curtas em inglês.
- Revisão de segurança independente apontou o vazamento de GUID para usuário sem permissão; corrigido antes da instalação. A revisão de encaixe foi feita manualmente (o subagente não abriu por limite de uso).

Testes: 53 JS (15 auto-advance, 14 trending, 24 painel), 164 verificações C#, 12 do pacote. Mutações: 37/37 pegas. Carga: 10/10 rodadas com CPU ocupada, sem falhas nem avisos. Builds 12.4 (net10.0) e 10.11 (net9.0) sem avisos.

Pendente: endereço real do Seerr, conferência visual da barra e do painel com login, e autorização para commit/release/produção. Backlog separado: `AvatarsList` também entrega GUIDs de playlist sem filtro por usuário (não foi introduzido nesta versão).

Correção depois do primeiro teste visual: o botão mostrava `0 trending, 0 in your library.` porque `ApiClient.ajax` só devolve JSON com `dataType: "json"`; sem isso vinha um `Response` e os contadores viravam zero. O painel agora envia `dataType: "json"` e o teste do painel imita o contrato real (devolve `Response` quando falta o `dataType`). Mutações: 38/38.

Confirmado na tela em 07/12, 15:21: depois da recarga forçada, o botão mostrou `4 trending, 2 in your library.` Backend e painel fechados.

## 16. Publicação 3.1.0.0 e catálogo

Decisão do dono: publicar contra o Jellyfin 12.0.0 (`targetAbi 12.0.0.0`) para o catálogo atender todo o 12.x, com asset `MediaBar-12.0.0.zip`. O csproj passa a usar 12.0.0 por padrão; o build 10.11 continua por parâmetro. Build 12.0.0 validado no `JellyfinTeste` 12.4 com a mesma suíte real: 2 itens para o admin, 0 para o restrito, refresh 403/200, cache sem a chave.

- Catálogo: `manifest.json` na raiz, repositório `https://raw.githubusercontent.com/iMund/jellyfin-plugin-media-bar/main/manifest.json`.
- Ordem: release com o zip, MD5 do asset como publicado, entrada nova no topo do manifest (mantendo a 3.0.4.0), commit do manifest, teste num Jellyfin limpo pelo catálogo, produção.
- README: catálogo como caminho principal, zip como alternativa e aviso de dono dos arquivos (chown no Linux, PUID/PGID no Docker).

### 16.1 Publicação

- Commits: `914738f` (servidor), `04a2d8c` (barra e painel), `b73375f` (pacote 3.1.0.0 para 12.0), `00b5b04` (manifest), enviados para `main`; tag anotada `v3.1.0.0`.
- Release: https://github.com/iMund/jellyfin-plugin-media-bar/releases/tag/v3.1.0.0 com `MediaBar-12.0.0.zip`; MD5 `3bc2410acc992d68ff417e1a574df40d`, SHA256 `febec08c6beec9b85b9fe80c02e0c5459643bf1c829c5167516f99a1b5acb9cb`; o asset baixado de volta confere com o zip local.
- Manifest: `3.1.0.0` no topo, `targetAbi 12.0.0.0`, mantendo `3.0.4.0`; version e targetAbi conferem com o `meta.json` do zip e o checksum com o asset publicado.
- Jellyfin 12.4 limpo (container temporário no servidor de produção, volume próprio): o catálogo viu `3.1.0.0`, instalou pelo catálogo, a pasta `Media Bar_3.1.0.0` foi criada pelo próprio Jellyfin (dono 0:0 no container) e o plugin ficou `Active` depois de reiniciar. Container e volume removidos.
- Produção: `MediaBar_3.0.4.0` movida para `plugins-backup/MediaBar_3.0.4.0-20261207-154237`; `MediaBar_3.1.0.0` extraída com dono `1000:1000`; DLL igual à do zip; `Loaded plugin: Media Bar 3.1.0.0`; `/web/index.html` com `v=3.1.0.0`; JS e CSS 200; `WebConfig`, `Trending` e `Trending/Refresh` anônimos 401; arquivo inexistente 404.
- Pendente do dono: em produção, abrir a configuração, ligar o Trending, digitar a URL e a chave do Seerr e testar; depois conferir a barra na home logado.
- O dono acrescentou o crédito aos autores originais no manifest (`170888c`), já em `main`; a versão e o checksum da 3.1.0.0 não mudaram.

## 17. Correção 3.1.0.1 (revisão do backend)

A revisão independente do backend, depois da publicação, encontrou três defeitos. Os três foram confirmados no código e corrigidos:

1. **GUID de item oculto na busca por TMDb.** Quando o GUID do cache deixava de casar e o plugin buscava por TMDb, a consulta filtrava só as bibliotecas do usuário; limite parental, tags e bloqueio por classificação ficavam de fora. Agora todo resultado da busca passa pela mesma revalidação `GetItemById<BaseItem>(id, user)` usada no caminho do GUID; se não for visível, o item fica `Hidden` e o GUID novo não é gravado no cache.
2. **Usuário vazio.** `GET /MediaBar/Trending` com API key recebia `Jellyfin-UserId` `000...0`, chamava `GetUserById(Guid.Empty)` (que lança no Jellyfin 12.4) e podia devolver 500; se a versão devolvesse `null`, o cache era limpo. Agora `ParseUserId` recusa `Guid.Empty` (401 no endpoint), e `Resolve` com usuário vazio devolve `Hidden` sem consultar o gerenciador e sem tocar no cache. Usuário desconhecido também devolve `Hidden`, nunca `Missing`.
3. **Hash com espaço na chave.** O refresh gravava o hash da chave trimada, mas a leitura calculava com a chave crua; a barra caía para playlist/biblioteca e o teste dizia conectado. `TrendingSourceHash` agora normaliza a chave com `Trim()`.

Testes de regressão escritos antes das correções e vistos falhar pelo motivo certo; depois das correções a suíte C# passou com 173 verificações. Mutações novas: hash sem trim, usuário vazio no controller, usuário vazio no lookup, usuário nulo voltando a limpar o cache e busca por TMDb sem revalidação.

Verificação final: 53 testes JS, 173 verificações C#, 12 do pacote; 43/43 mutações pegas; carga 10/10 no JS e 10/10 no C# com a CPU ocupada e sem processos sobrando; builds 12.0.0 (net10.0) e 10.11.10 (net9.0) sem avisos. Revisão do diff feita como passada separada (o subagente não abriu por limite do modelo gratuito), sem achado novo. Pacote `3.1.0.1` gerado com `targetAbi 12.0.0.0`, GUID mantido e `owner` igual ao manifest.

Essas correções entram na primeira versão do Media Bar+ (plugin separado, GUID novo); ver `planos/plugin-separado.md`. A versão 3.1.0.1 como fork do original foi descartada em 07/12/2026.

Pendente: commit, push, release e produção com autorização do dono; teste do em alta real com a API key de 68 caracteres do Seerr.

## 18. Correção 3.1.1.0 (ids do em alta e nome)

Defeito em produção: com 16 ids no `/MediaBarPlus/Trending` e 3 com logo, a barra caía na lista normal. O cache gravava `ItemId` com hífens (`ToString("D")`), mas o `/Items` devolve `Item.Id` sem hífens (`ToString("N")`); a comparação texto a texto não achava nenhum item.

- JS: `fetchTrendingItems` normaliza os dois lados (sem hífens, minúsculas).
- Servidor: `FindItemId` e `Resolve` devolvem `ToString("N")`; o cache antigo com hífens é lido pelo `Guid.TryParse` e reescrito sem hífens (`ItemIdChanged`).
- Teste de conexão: com o trending desligado, mostra "Connection OK. Trending is off.".
- Nome exibido "Media Bar Plus" e owner `Tavares (based on the work of MakD and IAmParadox27)`; GUID, DLL, rotas, configuração e dados não mudam.
- Versão 3.1.1.0.

Resultado: 214 verificações C#, 58 testes JS, 18 do pacote, 91/91 mutações pegas; build sem avisos e sem erros. Zip `dist/MediaBarPlus-12.0.0.zip`, 106.416 bytes, MD5 `6b1afbc83c8e2d00cc7c4a92e30d7242`, SHA256 `b58cee79290befe76afdde2500a4d1fe75f796c47a49aac538786fa255d1413f`. A correção da atualização 3.1.0.0 para 3.1.1.0 está em `planos/correcao-atualizacao.md`. Commit, push e release aguardam o dono; o manifest será atualizado com esse MD5.
