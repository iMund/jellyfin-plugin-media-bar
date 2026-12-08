# Media Bar Plus como plugin separado

Decisão do dono, 07/12/2026: o fork vira um plugin próprio, "Media Bar Plus", separado do Media Bar original.

## Identidade

| Item | Antes (fork do original) | Agora (Media Bar Plus) |
| --- | --- | --- |
| GUID | `08f615ea-2107-4f04-89cc-091035f54448` | `9d98372c-f86d-4053-b058-403201e4484b` |
| Nome | Media Bar | Media Bar Plus |
| Assembly/DLL | `Jellyfin.Plugin.MediaBar.dll` | `Jellyfin.Plugin.MediaBarPlus.dll` |
| Namespace | `Jellyfin.Plugin.MediaBar` | `Jellyfin.Plugin.MediaBarPlus` |
| Configuração | `Jellyfin.Plugin.MediaBar.xml` | `Jellyfin.Plugin.MediaBarPlus.xml` |
| Pasta de instalação | `Media Bar_<versão>` | `Media Bar Plus_<versão>` |
| Rotas do plugin | `/MediaBar/...` | `/MediaBarPlus/...` |
| ID da página | `mediaBarConfigurationPage` | `mediaBarPlusConfigurationPage` |
| Cache do em alta | `<dados>/MediaBar/trending.json` | `<dados>/MediaBarPlus/trending.json` |
| Metadados do assembly | Empresa `IAmParadox27`; produto/título `Jellyfin.Plugins.MediaBar` | Empresa `Tavares`; produto/título `Media Bar Plus`; crédito na descrição |

O GUID antigo continua no código só para detectar o original instalado. O namespace e o assembly mudaram porque os dois plugins ficam no mesmo processo: tipos com o mesmo nome completo fazem o `XmlSerializer` falhar com `InvalidCastException` e derrubam a configuração. Quem já usava o fork perde a configuração na troca; não há migração, por decisão do dono. A chave do Seerr e as opções precisam ser anotadas antes.

## Renomeação para Media Bar Plus (3.1.1.0)

Decisão do dono, 07/12/2026: o nome exibido passa de "Media Bar+" para "Media Bar Plus". O logo não muda.

- Mudam apenas textos: nome do plugin, título e textos da página de configuração, mensagens de log, nome das tarefas agendadas, `meta.json`, README e notas da release.
- Não mudam: GUID, DLL, namespace, rotas, id da página, pasta de dados, arquivo de configuração e cache do em alta. A atualização de quem já instalou continua funcionando.
- A pasta de instalação é derivada do nome, então passa a ser `Media Bar Plus_<versão>`; conferir se a pasta antiga `Media Bar+_<versão>` foi removida na atualização.
- O `owner` do `meta.json` passa a `Tavares (based on the work of MakD and IAmParadox27)`. O `manifest.json` fica com o dono; os endereços do GitHub continuam `iMund`.

## Rotas e página próprias

A primeira tentativa manteve as rotas `/MediaBar/...`. Com os dois plugins instalados, o Jellyfin registra duas ações para o mesmo caminho e devolve `AmbiguousMatchException` (500) em `/MediaBar/WebConfig` e `/MediaBar/{file}`. Isso também impedia o `slideshowpure.js` de carregar na página de configuração, porque ele é injetado pelo `index.html` servido por essa rota.

Correção: o plugin novo usa `/MediaBarPlus/...` em tudo (assets, em alta, refresh e aviso). O original fica com `/MediaBar/...`. As transformações do `index.html` e do `avatars/list.txt` também ganharam IDs próprios, para uma não substituir a outra no plugin File Transformation.

A página de configuração também ganhou um id próprio (`mediaBarPlusConfigurationPage`). O script antigo procura `mediaBarConfigurationPage` e, sem isso, inicializaria a página nova com a configuração do plugin antigo.

## Pontos que usam GUID, nome ou rota

- `src/Jellyfin.Plugin.MediaBar/MediaBarPlugin.cs`: `Id`, `Name`, GUID antigo para detecção.
- `src/Jellyfin.Plugin.MediaBar/Properties/AssemblyInfo.cs`: empresa, produto, título e crédito aos autores originais.
- `slideshowpure.js`: `CONFIG_PAGE_PLUGIN_ID` (salvar/carregar configuração pelo GUID), URLs `/MediaBarPlus/...` e o id da página.
- `src/Jellyfin.Plugin.MediaBar/Controllers/MediaBarController.cs`: rota `MediaBarPlus`.
- `src/Jellyfin.Plugin.MediaBar/Helpers/TransformationPatches.cs`: base dos assets embutidos (`../MediaBarPlus`).
- `tests/config-page.test.mjs`: GUID esperado no save, id da página e URL do teste de conexão.
- `empacotar.sh`: `PLUGIN_GUID`, `PLUGIN_VERSION`, nome no `meta.json`, DLL e conferências.
- `tests/packaging.test.sh`: nome da DLL nas pastas de teste.
- `README.md`: título, logo, pasta de instalação, nome do zip, aviso para desinstalar o original e exigência do File Transformation.
- `src/Jellyfin.Plugin.MediaBar/Configuration/config.html`: título, cabeçalho, marca, aviso e id da página.
- `src/logo.png`: logo aprovado (`planos/logo-media-bar-plus-aprovado.png`, 1838x1034).
- `manifest.json`: atualizado à parte pelo dono; não mexer.

A página de configuração usa `PluginPageInfo.Name`; o cliente web do Jellyfin 12.4 monta `configurationpage?name=` com `encodeURIComponent` e a API com `ApiClient.getUrl("web/ConfigurationPage", { name })`, então "Media Bar Plus" vira `Media%20Bar%20Plus` e o servidor compara com esse texto. Verificado no bundle instalado em produção.

No Jellyfin 10.11, o modo que busca o script do CDN do projeto original continua existindo no código, mas esse script chama `/MediaBar/...` e não conversa com as rotas novas. O pacote publicado é `targetAbi 12.0.0.0`, então esse modo não é usado na versão entregue.

## Detecção do original

- `MediaBarPlugin.OriginalMediaBarPluginId` guarda o GUID antigo.
- `MediaBarPlugin.IsOriginalMediaBarInstalled(IPluginManager?)` consulta `GetPlugin(GUID antigo)`.
- `MediaBarPlugin.RefreshOriginalWarning(IPluginManager?)` grava o resultado em `WebConfig.OriginalMediaBarInstalled`.
- `StartupService` chama `WarnIfOriginalInstalled`, que atualiza a flag e avisa no log uma vez por processo.
- O `BasePlugin.UpdateConfiguration` foi sobrescrito: depois de salvar, a flag é recalculada. Sem isso, o primeiro save apagaria o aviso até o próximo reinício.
- O `GetWebConfig` também recalcula a flag e avisa no log.
- A página de configuração lê a flag pelo `getPluginConfiguration` (rota `/Plugins/{GUID}/Configuration`), não por `/MediaBar/WebConfig`. Assim o aviso funciona com os dois plugins instalados.
- `WebConfig.OriginalMediaBarInstalled` é `[XmlIgnore]`: não vai para o XML de configuração.

## Testes

- GUID e nome do plugin (novo GUID, nome "Media Bar Plus", GUID antigo preservado para detecção).
- `GetPages` com o nome novo e o mesmo recurso embutido.
- Detecção com e sem o original (dublê de `IPluginManager`).
- Flag recalculada ao iniciar, ao consultar e depois de salvar; fora do XML.
- Rota própria `MediaBarPlus`.
- Página: GUID novo no load/save, id próprio, aviso visível com o original instalado e escondido sem ele.
- Cache do em alta gravado em `<dados>/MediaBarPlus/trending.json`, sem usar a pasta antiga, e lido de volta.
- Metadados do assembly: nome, versão, título, produto, empresa e crédito aos autores originais.
- Pacote: GUID, nome, DLL, `targetAbi`, owner e crédito no `meta.json`.
- O teste do pacote gera o zip em pasta temporária e não sobrescreve o zip entregue.

Mutações: GUID de volta ao antigo, nome de volta, detecção sempre falsa/verdadeira, flag nunca/sempre marcada, save sem recalcular, rota de volta, aviso invertido/escondido/visível, id da página de volta, URL do em alta de volta, cache do em alta na pasta antiga, GUID da página de volta, nome do meta errado, DLL errada, `[XmlIgnore]` removido, metadados do assembly de volta ao original.

Resultado: 194 verificações C#, 55 do JavaScript, 18 do pacote e 68/68 mutações pegas.

## Teste real em Jellyfin 12.4

Container limpo com `jellyfin/jellyfin:12.4.20261026-211555`, sem File Transformation, rodando o pacote `dist/MediaBar-12.0.0.zip` (MD5 `8a748829cf0da8b397010f13fc96540c`).

- Fase A (só Media Bar+): plugin carregado; `/MediaBarPlus/slideshowpure.js` 200 e `/MediaBar/slideshowpure.js` 404; página `Media%20Bar%2B` 200 e `Media%20Bar+` 404; configuração salva em `Jellyfin.Plugin.MediaBarPlus.xml`, sem o XML antigo; log do startup presente.
- Fase B (com o fork antigo): os dois plugins ativos; aviso do original no log; flag verdadeira no `/MediaBarPlus/WebConfig` e na configuração do plugin; `/MediaBarPlus/...` e `/MediaBar/...` respondem 200; as duas páginas abrem; cada plugin grava no seu XML e o save do novo preserva o aviso; sem `InvalidCastException` e sem `AmbiguousMatchException`.
- Fase C (sem o antigo): flag volta a falsa, aviso some e o script novo continua em 200.

Todas as fases passaram. A fase B usou um build 12.4.0 do fork antigo (GUID e DLL antigos). Container, volume e arquivos temporários foram removidos. O File Transformation não estava instalado no container, então a injeção real no `index.html` não foi exercitada nele; o callback é coberto pelos testes C# e a página de configuração foi exercitada no teste de navegador. A release usa uma cópia byte a byte do zip testado, com o nome `dist/MediaBarPlus-12.0.0.zip`.

## Pacote

- Zip testado: `dist/MediaBar-12.0.0.zip`, versão `3.1.0.0`, `targetAbi 12.0.0.0`, DLL `Jellyfin.Plugin.MediaBarPlus.dll`.
- Cópia de release, com os mesmos bytes: `dist/MediaBarPlus-12.0.0.zip`.
- MD5 `8a748829cf0da8b397010f13fc96540c`; SHA256 `941820b45c7824d34a9426a50bf9f2c3e3e5e182d32fcbf1259ff1f0165837bb`.
- O `manifest.json` foi atualizado à parte pelo dono, com o GUID novo, a tag `v3.1.0.0-plus`, o nome `MediaBarPlus-12.0.0.zip` e o checksum `8a748829cf0da8b397010f13fc96540c`. Não foi alterado por mim.

## Publicação

- Commit `cb02926` em `main`, com 36 arquivos: código, testes, README, manifest e planos.
- Tag anotada `v3.1.0.0-plus` no mesmo commit.
- Release `v3.1.0.0-plus` publicada (`https://github.com/iMund/jellyfin-plugin-media-bar/releases/tag/v3.1.0.0-plus`) com o asset `MediaBarPlus-12.0.0.zip`, 104041 bytes, SHA256 `941820b45c7824d34a9426a50bf9f2c3e3e5e182d32fcbf1259ff1f0165837bb`.
- Conferência pelo `sourceUrl` do manifest publicado: MD5 baixado `8a748829cf0da8b397010f13fc96540c`, igual ao checksum do catálogo.
- Os dois mockups (`planos/mockup-painel-moonbase.html` e `planos/mockup-trending.html`) ficaram fora do commit.

## Notas da versão 3.1.0.0 (Media Bar+)

- Primeira versão do Media Bar+ como plugin separado, com GUID próprio e rotas próprias.
- Traz as correções de visibilidade por usuário, usuário vazio e hash da chave do em alta.
- Desinstale o Media Bar original antes de instalar o Media Bar+. Os dois alteram a tela inicial e não podem rodar juntos.
- A configuração do fork antigo não é migrada: anote a URL e a chave do Seerr e reconfigure.
- Baseado no Media Bar original de MakD e IAmParadox27.

## Fora do escopo

- `manifest.json` foi atualizado à parte pelo dono; não mexer.
- Instalar no servidor de produção e conferir a barra com o File Transformation ficam com o dono.

## Estado da 3.1.1.0 (07/12/2026)

- Correção do em alta, renomeação e correção da atualização implementadas; ver `planos/correcao-trending-ids.md` e `planos/correcao-atualizacao.md`.
- A 3.1.1.0 remove no startup a 3.1.0.0 do mesmo Id, preserva a configuração no mesmo XML (com `.bak` da última configuração boa) e pede restart no log.
- 214 verificações C#, 58 testes JS, 18 do pacote, 91/91 mutações; build sem avisos e sem erros.
- Zip `dist/MediaBarPlus-12.0.0.zip`, 106.416 bytes: MD5 `6b1afbc83c8e2d00cc7c4a92e30d7242`, SHA256 `b58cee79290befe76afdde2500a4d1fe75f796c47a49aac538786fa255d1413f`, versão 3.1.1.0.
- O dono ainda precisa repetir o teste de atualização com esse zip num Jellyfin real. A publicação está registrada abaixo.

## Publicação da 3.1.1.0 (07/12/2026)

- Commit `893eef4` em `main`, com 23 arquivos.
- Tag anotada `v3.1.1.0` no mesmo commit.
- Release publicada em `https://github.com/iMund/jellyfin-plugin-media-bar/releases/tag/v3.1.1.0` com o asset `MediaBarPlus-12.0.0.zip`, 106.416 bytes.
- O asset baixado da release confere com o local: MD5 `6b1afbc83c8e2d00cc7c4a92e30d7242`, SHA256 `b58cee79290befe76afdde2500a4d1fe75f796c47a49aac538786fa255d1413f`.
- O `manifest.json` publicado em `main` aponta para a 3.1.1.0 com o mesmo checksum; a URL do asset responde 200.
