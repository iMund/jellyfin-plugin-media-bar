# Correção 3.1.1.0: ids do em alta com e sem hífen

## Problema

Em produção, com `TrendingEnabled=true` e `GET /MediaBarPlus/Trending` devolvendo 16 ids (3 com logo), a barra cai na lista normal.

## Causa

`JellyfinTrendingLibraryLookup` grava `ItemId` com `Guid.ToString("D")` (com hífens). O `/Items` do Jellyfin devolve `Item.Id` com `ToString("N")` (sem hífens). `fetchTrendingItems` compara texto com texto (`byId.get(id)`) e não encontra nenhum item, então o em alta fica inativo.

## Correção

- JS: normalizar os dois lados antes de comparar (tirar hífens e passar para minúsculas), em `fetchTrendingItems`.
- Servidor: devolver os ids em `ToString("N")` em `FindItemId` e `Resolve`, mantendo a leitura do cache antigo (o `Guid.TryParse` já aceita os dois formatos).
- Cache antigo com hífens: ao resolver pelo GUID, marcar `ItemIdChanged` quando o texto gravado difere do novo, para o cache ser reescrito sem hífens.
- Botão "Save and test connection": com o trending desligado, mostrar que a conexão está OK mas o em alta está desligado.

## Arquivos

- `src/Jellyfin.Plugin.MediaBar/Services/JellyfinTrendingLibraryLookup.cs`
- `slideshowpure.js` (`fetchTrendingItems` e `ConfigPage.testTrending`)
- `tests/trending.test.mjs`: cenários com ids em formatos diferentes nos dois sentidos.
- `tests/config-page.test.mjs`: cenário do teste com o trending desligado.
- `tests/plugin-checks/Program.cs`: formato do id, leitura e migração do cache antigo.
- Versão `3.1.1.0`: `Jellyfin.Plugin.MediaBar.csproj`, `AssemblyInfo.cs`, `empacotar.sh`, README e testes de versão.

## Testes

- Trending devolve ids com hífens (maiúsculos) e `/Items` devolve ids sem hífens (minúsculos): a barra entra no modo em alta, na ordem do Seerr.
- Trending devolve ids sem hífens (maiúsculos) e `/Items` devolve ids com hífens (minúsculos): idem.
- `FindItemId` devolve o id sem hífens.
- Cache antigo com hífens resolve para o item e é reescrito sem hífens.
- Teste de conexão com o trending desligado mostra "Connection OK. Trending is off." e salva `TrendingEnabled=false`.

## Mutações

- Voltar a comparação do JS a texto puro: os dois cenários novos falham.
- Tirar o `toLowerCase` da normalização: os cenários com maiúsculas falham.
- Voltar o servidor para `ToString("D")`: as verificações de formato falham.
- Não marcar `ItemIdChanged` na resolução por GUID: a verificação de migração do cache falha.
- Ignorar o estado do trending no teste de conexão: o cenário do aviso falha.

## Versão

`3.1.1.0`, `targetAbi 12.0.0.0`, zip `MediaBarPlus-12.0.0.zip`. O `manifest.json` fica com o dono; o MD5 novo será informado.

## Notas da versão 3.1.1.0

- Corrige o em alta que não aparecia na barra: os ids são comparados com e sem hífen.
- O cache antigo com hífens é lido e reescrito no formato do Jellyfin.
- O teste de conexão avisa quando o trending está desligado.
- Nome exibido "Media Bar Plus"; GUID, DLL, rotas, configuração e dados não mudam.
- Owner do pacote: Tavares (based on the work of MakD and IAmParadox27).

## Resultado (07/12/2026)

- Testes: 214 verificações C#, 58 testes JS, 18 do pacote.
- Mutações: 91/91 pegas. A primeira rodada deixou escapar "normalização sem minúsculas" porque os ids de teste eram só dígitos; os ids ganharam letras e a mutação passou a derrubar os dois cenários.
- Zip: `dist/MediaBarPlus-12.0.0.zip`, 106.416 bytes, versão 3.1.1.0, `targetAbi 12.0.0.0`, nome "Media Bar Plus", owner Tavares; MD5 `6b1afbc83c8e2d00cc7c4a92e30d7242`, SHA256 `b58cee79290befe76afdde2500a4d1fe75f796c47a49aac538786fa255d1413f`.
- A correção da atualização 3.1.0.0 para 3.1.1.0 está em `planos/correcao-atualizacao.md`: remoção da versão antiga no startup, configuração carregada sem o cache do Jellyfin e `.bak`.
- Release publicada em `v3.1.1.0`; o `manifest.json` publicado aponta para este zip.
