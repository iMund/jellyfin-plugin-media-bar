# Media Bar Plus 3.4.1.0 — logos no idioma certo, fundo escuro e Play no celular

Versão 3.4.1.0, sem mudança de nome, GUID, DLL, rotas ou pasta de dados.
Commit, push e release só depois do ok do dono.

## 1. Logos no idioma errado

### Defeito e causa

O dono viu logos em árabe e espanhol num servidor em português. O caminho da
série está em `src/Jellyfin.Plugin.MediaBar/Services/TrendingLogoService.cs`:

- `RequestSeriesLogoAsync` passa `series.PreferredMetadataLanguage` (linha 132).
  Esse campo é só a sobrescrita do próprio item; numa biblioteca normal ele vem
  vazio. O idioma efetivo é `item.GetPreferredMetadataLanguage()`, que cai para
  os pais, a pasta da biblioteca, as opções da biblioteca e, por fim, o servidor
  (conferido no Jellyfin 12.0/12.4: `BaseItem.GetPreferredMetadataLanguage`).
- `ChooseLogo` (linhas 154–190) compara o idioma de forma exata e, se não acha,
  pega a maior largura de **qualquer** idioma (linha 189). Por isso entra árabe
  ou espanhol quando não há logo em português.
- A comparação exata não casa `pt-BR` (servidor) com `pt` (imagem).

O caminho do filme (`RequestLogoAsync`, linhas 90–104) usa
`IProviderManager.QueueRefresh`. O Jellyfin escolhe a imagem com
`item.GetPreferredMetadataLanguage()` (idioma efetivo), mas também compara de
forma exata, coloca `en` antes de “sem idioma” e usa nota arredondada + votos,
não a largura. Ou seja: respeita o idioma efetivo, mas não a regra pedida e
ainda pode cair em qualquer idioma.

A logo exibida na barra não busca nada: `slideshowpure.js` monta a URL
`/Items/{id}/Images/Logo` com a imagem que o Jellyfin já tem (linhas 2746–2748,
2932–2937) e só mostra itens com `ImageTags.Logo` (1815, 2044). Corrigir o que
é gravado corrige a barra; não há uma segunda escolha no navegador.

### Regra de escolha

Para qualquer item, com o idioma efetivo do item:

1. logo no idioma preferido, comparando o código inteiro ou as duas primeiras
   letras sem diferenciar maiúsculas (`pt-BR` casa com `pt`);
2. logo sem idioma;
3. logo em `en`;
4. qualquer outro idioma.

Dentro de cada grupo: maior `CommunityRating`, depois maior `Width`. Empate
final pela URL em ordem estável, para o resultado não depender da ordem dos
provedores.

### Mudanças

- `TrendingLogoService.cs`:
  - `ChooseLogo` recebe `item.GetPreferredMetadataLanguage()`.
  - `ChooseLogo` implementa os quatro grupos e a ordenação acima.
  - `RequestLogoAsync` recheca `item.HasImage(ImageType.Logo, 0)` antes de
    consultar e antes de gravar; se uma logo apareceu no meio do caminho,
    devolve `Skipped` e não sobrescreve. Isso também protege uma escolha manual
    feita enquanto o pedido estava na fila.
  - O caminho deixa de ser só da série: busca as imagens remotas de logo para
    qualquer item do trending (filme ou série); se houver uma escolhida,
    `SaveImage` + `UpdateToRepositoryAsync` (mesmo par já usado na série).
  - Se não houver logo remoto:
    - série continua devolvendo `Attempted` sem `QueueRefresh` (evita a
      reconciliação de temporadas/episódios);
    - filme e demais itens mantêm o `QueueRefresh` atual como fallback, com
      `ReplaceAllImages=false` e `ReplaceImages` vazio, para tentar imagem
      embutida/local. O caminho de filme com logo remoto deixa de baixar outras
      imagens que faltam; só grava a logo. O fallback ainda pode preencher
      outras imagens que faltam, como hoje; fica registrado no relatório.
- `tests/plugin-checks/Program.cs`: dublês ganham `GetLibraryOptions` e
  `GetCollectionFolders`; o estático `BaseItem.LibraryManager` é apontado para
  o dublê nos cenários de idioma efetivo e restaurado no fim; novo
  `RecordingMovie` para o caminho de filme; novos cenários de idioma efetivo,
  ordem, nota, largura, desempate por URL, filme e série.
- Versão: `Jellyfin.Plugin.MediaBar.csproj` (`<Version>3.4.1.0</Version>`),
  `Properties/AssemblyInfo.cs` (`AssemblyVersion`), `empacotar.sh`
  (`PLUGIN_VERSION`) e `README.md` (pasta de instalação). O `manifest.json`
  só entra no commit de release, depois do ok do dono.

### Logo já gravada no idioma errado

Não trocar sozinha. O cache só guarda `LogoAttemptedAt`, que é marcado mesmo
quando nenhuma imagem foi encontrada; não guarda URL, idioma nem se a imagem
foi escolhida pelo plugin ou à mão. O `ItemImageInfo` do Jellyfin também não
tem idioma. Usar a data como pista poderia sobrescrever uma escolha manual do
dono. A 3.4.1.0 corrige as próximas buscas e não toca em logo existente. Quem
quiser trocar uma logo antiga usa o editor de imagens do Jellyfin. Isso vai no
relatório.

### Testes (falham antes, passam depois)

Servidor/biblioteca em `pt-BR`, item sem sobrescrita:

| Imagens disponíveis | Escolhida |
|---|---|
| `pt`, sem idioma, `en`, `ar` | `pt` |
| sem idioma, `en`, `ar` | sem idioma |
| `en`, `ar` | `en` |
| só `ar` | `ar` |

Mais:

- item com sobrescrita `es` vence a biblioteca `pt-BR`;
- dentro do grupo, nota 8 vence nota 5; nota igual, largura 300 vence 200;
- nota e largura iguais: a URL menor em ordem estável vence, não importa a
  ordem em que os provedores devolveram;
- filme com logo remoto grava a escolhida e **não** enfileira refresh;
- filme sem logo remoto continua no `QueueRefresh` (testes atuais preservados);
- série sem logo remoto não enfileira refresh (teste novo, sem mexer no
  `serieSemLogo` atual);
- logo que aparece antes da gravação vira `Skipped` e não é sobrescrita;
- `HasLogo`, item bloqueado, item ausente e falha continuam iguais.

Mutações que os testes têm de pegar: voltar a `PreferredMetadataLanguage`;
comparar só o código inteiro; inverter sem idioma e `en`; usar só largura;
ignorar nota; remover o desempate por URL; remover o fallback de filme;
enfileirar refresh para série; gravar por cima de logo existente.

## 2. Fundo claro demais

Comparação aprovada pelo dono: `planos/mockup-fundo-3.4.1.0.html` e
`planos/mockup-fundo-3.4.1.0.png` (slide claro quase branco e slide escuro,
hoje e proposta).

Proposta: só escurecer, sem mexer em layout, cor de texto ou botão.

- Trocar o gradiente de `130deg` do `.gradient-overlay`
  (`slideshowpure.css:541–556`) por um véu forte da esquerda para a direita:
  `rgba(0,0,0,.94)` em 0%, `.91` em 14%, `.82` em 30%, `.68` em 40%, `.50` em
  46%, `.22` em 52% e `0` em 58%.
- Manter o `.backdrop-overlay` de `rgba(0,0,0,.2)` (`slideshowpure.css:528–539`).
- No retrato do celular (`slideshowpure.css:887–908`), o mesmo véu vira vertical
  de baixo para cima, porque o texto é centralizado: `.94` embaixo, `.82` em
  30%, `.50` em 46% e `0` em 58% (medidos de baixo para cima).
- O layout plate tem um painel opaco `var(--plate)` atrás do texto
  (`slideshowpure.css:1042–1057`) e um override de gradiente mais fraco
  (`1089–1096`). O painel já segura o texto; o override fica como está para não
  escurecer a imagem além do necessário. Conferir no teste visual que o plate
  não regride.

O véu forte foi escolhido para dar leitura firme sobre fundo quase branco e
sumir antes do lado direito; no fundo escuro ele não vira um bloco preto porque
o lado direito da imagem continua intacto.

Aplicado no CSS conforme a comparação aprovada, coberto por
`tests/background-gradient.test.mjs`.

## 3. Play no celular

### Defeito e causa

O Play atual (`slideshowpure.js:2228–2286`, chamado em `3368–3389`) descobre uma
sessão em `/Sessions?deviceId=...`, escolhe `sessions[0]` e manda
`POST /Sessions/{id}/Playing?playCommand=PlayNow`. Quem deve tocar é o servidor
devolvendo um comando pela conexão da sessão. No celular isso não inicia a
reprodução: a sessão escolhida pode ser antiga/outra, e nos apps o caminho não
é o mesmo do botão Play da interface. Com o limite do JellyPix, o
`PlaybackInfo` que mostraria o aviso nem chega a sair da página.

### Correção

Chamar o `playbackManager` da própria interface do Jellyfin, de forma síncrona
dentro do clique, com o item que já está carregado:

```js
playbackManager.play({ items: [item] });
```

É o mesmo caminho do botão Play da página de detalhes, tanto no controlador
legado (`itemDetails/index.js:1963–1967`) quanto na tela moderna
(`PlayOrResumeButton.tsx:69–74`): o `POST /Items/{id}/PlaybackInfo` sai da
página, então o JellyPix e qualquer outro plugin que envolva `fetch`/XHR
continuam vendo a resposta 403 e mostrando o aviso de telas.

O `playbackManager` não é global no Jellyfin 12. Descoberta defensiva, uma vez
por página:

1. `window.playbackManager`, se existir (versões antigas);
2. `window.Emby.playbackManager`, se existir;
3. runtime do webpack: empurrar um chunk vazio em `self.webpackChunk` para
   receber `__webpack_require__`; varrer as fábricas `req.m` atrás das que
   contêm `playbackManager`, `getCurrentPlayer` e `queueNext`; exigir só essas
   e **desembrulhar todos os valores exportados** (o bundle real exporta
   `{ f: singleton }`, não o objeto direto), procurando o objeto com `play`,
   `getPlayerInfo`, `getCurrentPlayer` e `queueNext`. Conferido no Jellyfin
   12.4 real: a fábrica 68221 devolve o singleton usado pelo app, e `req(id)`
   devolve sempre a mesma instância;
4. Se nada for encontrado, se `play` lançar erro de forma síncrona ou se a
   promessa de `play` rejeitar, abrir `/details?id={id}` pelo `Emby.Page.show`
   (ou `location.href`), como fallback explícito. A rejeição assíncrona é
   tratada com `.catch`; antes de navegar, confere que a barra ainda está na
   página para não puxar o usuário de volta depois de uma reprodução que já
   começou. Nada de falhar em silêncio.

O item vem de `STATE.slideshow.loadedItems[itemId]`; o botão só é criado depois
que o item foi carregado, então não há `fetch` antes do play. Se o item não
estiver no estado (caso defensivo), monta `{ Id: itemId }`; o playbackManager
busca os dados.

Remover `ApiUtils.playItem` e `ApiUtils.getSessionId` (caminho antigo). Não
sobra chamada a `/Sessions`.

### Apps Android e iOS

Os dois apps que embutem a interface web carregam o mesmo `slideshowpure.js` no
webview. O `playbackManager` é o mesmo; ele escolhe o player nativo registrado
pelo `NativeShell` (`window.NativeShell.getPlugins()`), que no app recebe o
comando de reprodução. O `PlaybackInfo` continua saindo da página, então o
aviso do JellyPix também vale nos apps. Swiftfin é interface nativa e não
carrega a barra; não há o que corrigir nele.

Só dá para confirmar no aparelho real: o toque no botão, o player nativo
abrindo e o aviso do JellyPix aparecendo com o limite atingido. No navegador
do celular e no Chrome headless dá para provar a chamada e o `PlaybackInfo`.

### Testes

Novo `tests/play-mobile.test.mjs`, Chrome headless com largura de celular e
layout `layout-mobile`:

- **toque no Play**: com um `playbackManager` falso no runtime do webpack,
  exportado como `{ f: manager }` (o formato real do bundle), o clique chama
  `play({ items: [item] })` **de forma síncrona** (antes do primeiro `await`),
  e nenhuma requisição a `/Sessions` é feita. Antes da correção falha: chama o
  caminho antigo e não chama o player.
- **PlaybackInfo da página**: o player falso faz `POST /Items/{id}/PlaybackInfo`;
  o servidor de teste responde 403 com `X-JellyPix-Aviso: telas`; o teste
  confere que a resposta chegou à página, que é o que o JellyPix precisa ver.
- **fallback sem player**: sem player descoberto, o clique chama
  `Emby.Page.show` com `/details?id={id}`. Antes da correção não chama.
- **fallback com rejeição**: o player falso devolve uma promessa rejeitada
  (simula o 403 do limite de telas); depois do `catch`, a página do item abre.
- **botão (i)**: no celular, abre a página do item (já funciona; guarda de
  regressão).
- **coração**: no celular, manda `POST /UserFavoriteItems/{id}` e marca o botão
  (já funciona; guarda de regressão).
- **sem sessão antiga**: o teste registra as URLs e falha se aparecer
  `/Sessions`.

Também foi rodada uma sonda no Jellyfin 12.4 real (Chrome headless na página de
login): o runtime recebe o chunk, as duas únicas fábricas com `playbackManager`
são encontradas, e a 68221 devolve o singleton com `play`, `getPlayerInfo`,
`getCurrentPlayer` e `queueNext`. Isso não substitui o teste automatizado, mas
confirma o formato do bundle real.

Mutações: voltar ao `POST /Sessions`; chamar o player fora do clique/atrás de
`await`; remover o fallback síncrono; remover o `.catch` da rejeição; trocar
`items` por `ids`; usar `sessions[0]`; não desembrulhar o export do módulo.

## 4. Ordem e aceite

1. Aprovar a comparação do fundo (item 2).
2. Escrever os testes de logo e de Play; confirmar que falham pelo motivo certo.
3. Implementar logos, Play e, com o ok visual, o degradê.
4. Rodar a suíte inteira, mutação, carga e revisões de diff/segurança.
5. Gerar o zip em `dist/`, sem commit, push ou release; entregar MD5/SHA256 e
   o que só o aparelho real confirma.

## Revisão 1 — encaixe no código real

Revisor independente reprovou a primeira versão. Achados e tratamento:

1. **Teste de idioma efetivo não rodava.** `GetPreferredMetadataLanguage` usa o
   estático `BaseItem.LibraryManager`. Tratado: o plano agora aponta o estático
   para o dublê e restaura no fim; o dublê ganha `GetLibraryOptions` e
   `GetCollectionFolders`.
2. **Filme puro não persiste no teste.** `BaseItem.UpdateToRepositoryAsync`
   chama o estático `LibraryManager.UpdateItemAsync`, que o dublê não cobre.
   Tratado: novo `RecordingMovie` com override, como o `RecordingSeries`.
3. **Versão não era atualizada.** Tratado: csproj, `AssemblyInfo.cs`,
   `empacotar.sh` e README entram na 3.4.1.0; manifest só no release.
4. **Fallback só cobria erro síncrono.** `play` devolve promessa. Tratado:
   `.catch` com navegação para a página do item, com guarda para não navegar
   depois de sair da barra; teste de rejeição incluído.
5. **Descoberta não desembrulhava o export.** O bundle exporta `{ f: singleton }`.
   Tratado: varrer todos os valores exportados; teste usa `{ f: manager }`.
6. **Layout plate ficava com o gradiente fraco.** Tratado: o painel opaco
   `var(--plate)` já cobre o texto; o override fica como está de propósito, e o
   teste visual confere que não regride.
7. **Teste da série sem logo não verificava `QueueRefresh`.** Tratado: teste
   novo, separado do `serieSemLogo` existente, com `QueueRefreshes.Count == 0`.
8. **Faltava o desempate por URL.** Tratado: cenário com mesma nota e largura,
   ordem de provedores invertida, e mutação específica.
9. **Citação do Play era só do controlador legado.** Tratado: citada também a
   tela moderna `PlayOrResumeButton.tsx:69–74`.
10. **Escopo de “qualquer item”.** Tratado: o texto fala em itens do trending
    (filme/série) e no fallback para os demais tipos; o modo biblioteca não
    busca logo faltante e continua só com `ImageTags.Logo`.

## Revisão 2 — plataforma, segurança e operação

Feita como passada separada (o revisor automático não abriu por limite de uso).
Veredito: **APROVADO com ressalvas registradas**.

- **Webpack interno:** é dependência de API interna, mas confinada à descoberta
  do player, com três níveis de fallback. A varredura restringe as fábricas a
  quem contém `playbackManager` + `getCurrentPlayer` + `queueNext`; no 12.4 real
  só a 68221 casa, e `req(id)` devolve o mesmo singleton. Se o bundle mudar, a
  descoberta falha e a página do item abre; não fica em silêncio.
- **Gesto no iOS:** a chamada é síncrona no clique, igual ao botão nativo; o
  `PlaybackInfo` sai da página. É o máximo que dá para garantir sem aparelho.
- **Apps:** Android e iOS com webview usam o mesmo `playbackManager` e o player
  nativo via `NativeShell.getPlugins()`. O aviso do JellyPix continua no caminho
  do `PlaybackInfo`; só o aparelho real confirma o toque e o player nativo.
- **Logo existente:** não é tocada; a rechecagem antes de gravar evita corrida
  com uma escolha manual. O cache e o `ItemImageInfo` não permitem distinguir
  com segurança, então não há troca automática.
- **Fallback de filme:** o `QueueRefresh` só roda quando não há logo remoto e
  pode preencher outras imagens que faltam, como já acontecia; não há
  concorrência com o `SaveImage` no mesmo item. Fica registrado no relatório.
- **Fundo:** o véu forte é só escurecimento; o lado direito não muda e o painel
  do plate continua opaco. Sem risco de acessibilidade no texto (aumenta o
  contraste); o fundo escuro não vira bloco preto porque a metade direita
  permanece intacta. O dono aprovou a comparação nova; o CSS foi aplicado.

## Implementação e medições

- Versão 3.4.1.0 em `Jellyfin.Plugin.MediaBar.csproj`, `AssemblyInfo.cs`,
  `empacotar.sh` e README. `manifest.json` segue na 3.4.0.0 até o release.
- Fundo aplicado exatamente como aprovado: `90deg` no computador e `to top` no
  retrato do celular, paradas `0.94/0.91/0.82/0.68/0.5/0.22/0` em
  `0/14/30/40/46/52/58%`; plate e backdrop-overlay intactos.
- Descoberta do playbackManager: `window.playbackManager`,
  `window.Emby.playbackManager` e, no Web 12, o singleton exportado pelo módulo
  `68221` do webpack (`{ f: ... }`). Confirmado no runtime do 12.4 e nos
  bundles 12.1, do app Tizen e do build atual do web-client-source. Se o módulo
  sumir ou perder o export, abre a página do item.
- Testes: 365 verificações C#, 125 testes JS, 18 testes de pacote. Carga do
  Play: 12 rodadas com CPU ocupada, 0 falhas. Mutações: 18 aplicadas, todas
  pegas (a C2 expôs um teste fraco e foi corrigida antes de fechar).
- Zip: `dist/MediaBarPlus-12.0.0.zip`, 120.722 bytes, SHA256
  `229a1f762ca6188ecad6f1468f06c33a9b5e34cfe69e0a8533459e9a0819a31c`.
- Release 3.4.1.0 autorizada pelo dono depois do teste nos aparelhos; o asset
  é o zip acima, sem regerar.
- Release publicada em `v3.4.1.0`, commit de release e asset conferido pelo
  SHA256 `229a1f762ca6188ecad6f1468f06c33a9b5e34cfe69e0a8533459e9a0819a31c`.
