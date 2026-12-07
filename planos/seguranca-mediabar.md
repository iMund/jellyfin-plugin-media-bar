# Segurança do Media Bar: endpoints anônimos, SVG e versão

Status: concluído em 07/12/2026. Versão 3.0.4.0 publicada na release e instalada em produção, com a 3.0.3.0 guardada em backup. Produção validada depois do restart.

## 1. Problema

Os quatro achados menores têm a mesma forma: um dado que o servidor ou o administrador controla chega ao navegador de outro usuário sem uma barreira clara.

| # | Achado | Onde | Efeito |
| --- | --- | --- | --- |
| 1 | `POST MediaBar/Avatar/List` responde sem autenticação | `src/Jellyfin.Plugin.MediaBar/Controllers/MediaBarController.cs:66` | Qualquer pessoa na rede pode mandar um corpo e fazer o plugin consultar playlists e usuários. O File Transformation 3.0.3.0 não usa essa rota: ele chama o método por reflexão, no mesmo processo (`StartupService.cs:64-67`; `TransformationHelper.ApplyTransformation` do File Transformation). A rota é código morto e superfície pública. |
| 2 | `GET MediaBar/WebConfig` responde sem autenticação | `MediaBarController.cs:79` | Expõe a configuração web do plugin, inclusive os SVGs, para qualquer um. O JS do fork não usa essa rota: a configuração chega pelo JSON injetado no `index.html` (`TransformationPatches.BuildIndexHtml`). |
| 3 | SVG do administrador vai para `innerHTML` com validação só de prefixo | `slideshowpure.js:240-252`, usos em `:2745` e `:2799` | Um SVG com `<script>`, `onload`, `<foreignObject>`, `href` externo ou `style` executa ou carrega recursos na home de todos os usuários. O administrador é privilegiado, mas uma conta de administrador comprometida não deve virar execução de código persistente para os demais. |
| 4 | `If-None-Match` compara o valor inteiro | `MediaBarController.cs:50` | `"etag", "outro"`, `W/"etag"` e `*` não são reconhecidos; o cache deixa de responder 304 e o arquivo é reenviado. É correção de protocolo, não de sigilo. |
| 5 | `config.VersionString.Trim()` pode estourar com nulo e o valor entra cru na URL | `TransformationPatches.cs:161` | Configuração com `VersionString: null` derruba a injeção do `index.html` (NullReferenceException). Um valor com aspas quebra o atributo `href` do CSS e pode injetar atributos. A URL do CDN só é usada em 10.11; em 12.4 o asset é sempre embutido, mas o código compila e roda nos dois. |

## 2. Decisões

1. **Remover `POST MediaBar/Avatar/List`, não apenas autorizar.** O callback do File Transformation é em processo; a rota HTTP não é usada por nenhum cliente. Remover elimina a superfície em vez de mantê-la com uma política que ninguém exercita. O método estático `TransformationPatches.AvatarsList` continua público porque o File Transformation o encontra por reflexão.
2. **`GET MediaBar/WebConfig` passa a exigir autenticação (`[Authorize]`).** A rota fica para compatibilidade com quem já a consome; a barra não depende dela. Não é preciso exigir administrador: é configuração de exibição, não segredo.
3. **`GetFile` continua anônimo.** É o `slideshowpure.js`/`.css` carregado por `<script>`/`<link>` na home, sem cabeçalho de autenticação. O conteúdo é estático e não tem segredo.
4. **Sanitizar o SVG no navegador, antes de guardar em `CONFIG.IMAGE_SVG`.** A barreira fica no ponto em que o dado vira HTML. O sanitizador:
   - usa `DOMParser` com `image/svg+xml` (documento inerte; script não roda na análise);
   - rejeita `<!DOCTYPE`/`<!ENTITY`, raiz que não seja `svg`, `parsererror` e SVG sem nenhum elemento desenhável;
   - percorre a árvore e remove qualquer elemento fora da lista permitida (`svg`, `g`, `path`, `circle`, `ellipse`, `rect`, `line`, `polyline`, `polygon`, `defs`, `symbol`, gradientes, `stop`, `clipPath`, `mask`, `use`, `title`, `desc`);
   - remove qualquer atributo fora da lista de apresentação/geometria; `style`, `on*`, `href` externo, `xlink:href` externo e `url(...)` que não aponte para `#id` local ficam de fora;
   - mantém `use` só quando o `href` aponta para um `id` que existe dentro do próprio SVG;
   - serializa de volta e confere que o resultado começa com `<svg` e não contém elemento executável;
   - usa `Object.prototype.hasOwnProperty` para não aceitar `constructor`/`__proto__` como chave de SVG.
5. **Se o SVG for rejeitado ou ficar sem desenho, mantém o padrão.** Falha fechada: o ícone padrão aparece em vez de um SVG parcial ou vazio.
6. **Versão do CDN:** `ResolveAssetBaseUrl` normaliza nulo/espaço, valida a referência com uma allowlist conservadora (letras, números, `.`, `_`, `-`, `/`; sem `..`, `//`, barra nas pontas ou segmento começando com pontuação) e cai para o asset embutido quando o valor não serve. `BuildIndexHtml` faz escape de HTML na base e na versão antes de montar `href`/`src`, como defesa em profundidade.
7. **ETag:** comparação de lista com aspiras, `W/` (comparação fraca exigida pelo `If-None-Match`) e `*`. O `ETag` continua sendo o SHA-256 do conteúdo entre aspas.
8. **Versão 3.0.4.0.** A DLL, o `meta.json` e o zip mudam de versão para não confundir o teste com a 3.0.3.0 já instalada em produção. O README e a release só mudam quando o dono autorizar a publicação.

## 3. O que muda em cada arquivo

### 3.1 `src/Jellyfin.Plugin.MediaBar/Controllers/MediaBarController.cs`

- Remove a action `GetAvatarsList` e os `using` que só existiam para ela.
- Mantém `GetFile` anônimo.
- Adiciona `[Authorize]` em `GetWebConfig`.
- Extrai `public static bool IfNoneMatchMatches(string? header, string etag)` para testar a lista, o `W/` e o `*` sem subir servidor.
- `GetFile` chama o helper para cada valor de `Request.Headers.IfNoneMatch`.

### 3.2 `src/Jellyfin.Plugin.MediaBar/Configuration/PluginConfiguration.cs`

- Adiciona `public static bool IsSafeVersionRef(string? version)` com a allowlist descrita.
- `UsesEmbeddedAssets` continua aceitando nulo e espaço.

### 3.3 `src/Jellyfin.Plugin.MediaBar/Helpers/TransformationPatches.cs`

- `ResolveAssetBaseUrl` usa `config.VersionString` sem `.Trim()` direto; se `UsesEmbeddedAssets` não decidir, normaliza e valida antes de montar a URL.
- `BuildIndexHtml` aplica `WebUtility.HtmlEncode` em `assetBaseUrl` e `assetVersion` antes de substituir no template.
- `IndexHtml` registra aviso quando a versão configurada é inválida e o asset embutido foi usado (fora do 12.x).
- O JSON injetado continua usando `System.Text.Json`, que já escapa `<`, `>`, `&` e aspas.

### 3.4 `slideshowpure.js`

- Adiciona as listas de elementos/atributos e `sanitizeImageSvg`.
- `applyImageSvgOverrides` valida cada valor com o sanitizador, ignora nulos/vazios sem aviso, rejeita chaves herdadas e só troca o padrão quando há conteúdo seguro.
- Nenhuma mudança de layout, de tempo ou de comportamento da barra.

### 3.5 Testes

- `tests/plugin-checks/Program.cs`: ETag (exato, lista, fraco, curinga, vírgula dentro de aspas, nulo), versão nula, versão inválida com aspas, branch segura, escape de atributo, `[Authorize]` em `WebConfig` e ausência de `GetAvatarsList` por reflexão.
- `tests/config-page.test.mjs`: SVG seguro aceito; SVG com `onload`, `script`, `foreignObject`, `style`, `href` externo e `javascript:` neutralizado; SVG sem desenho mantém o padrão; chave `constructor` não vira configuração; renderização de `createSpecLine` não executa script.
- `tests/packaging.test.sh` e `empacotar.sh`: versão 3.0.4.0.
- `tests/auto-advance.test.mjs`: sem cenário novo; a suíte serve para provar que a barra continua carregando e avançando depois da mudança.

## 4. Casos de erro

| Caso | Resposta esperada |
| --- | --- |
| `If-None-Match: "x", "etag"` | 304 |
| `If-None-Match: W/"etag"` | 304 |
| `If-None-Match: *` | 304 |
| `If-None-Match: "outro"` | 200 com o arquivo |
| `If-None-Match` ausente ou vazio | 200 |
| `VersionString = null` em 10.11 | asset embutido, sem exceção |
| `VersionString = 2.4.12.0" onload="x` | asset embutido; nenhum atributo novo no HTML |
| `VersionString = feature/foo` | CDN `...@feature/foo` |
| SVG com `onload`/`script`/`foreignObject` | elemento/atributo removido; script não executa |
| SVG com `href="https://..."` em `use` | `use` removido |
| SVG com `fill="url(https://...)"` | atributo removido |
| SVG só com `script` | mantém o ícone padrão |
| Chave `constructor` em `ImageSvgs` | ignorada |
| `POST /MediaBar/Avatar/List` anônimo | 404 (rota removida) |
| `GET /MediaBar/WebConfig` anônimo | 401 |
| `GET /MediaBar/slideshowpure.js` anônimo | 200 |

## 5. Testes e mutações

Ordem: escrever os testes, rodar e confirmar que falham pelo motivo certo; só depois implementar.

Mutações que os testes precisam pegar:

1. Trocar `IfNoneMatchMatches` por igualdade simples: lista, fraco e curinga falham.
2. Remover `[Authorize]` de `GetWebConfig`: o check de reflexão falha.
3. Recolocar a action `Avatar/List`: o check de reflexão falha.
4. Tirar o guard de nulo de `VersionString`: o teste de versão nula estoura.
5. Tirar o `HtmlEncode`: o teste de aspas encontra `" onload="` cru.
6. Reverter o sanitizador para o teste de prefixo: o cenário de `script`/`onload` executa ou deixa o elemento no DOM.
7. Trocar `hasOwnProperty` por `in`: a chave `constructor` altera a configuração.
8. Remover a checagem de `use`: o `href` externo sobrevive.

## 6. Validação

1. Suíte completa: 25+ checks C#, 15 cenários de navegador, 7+ da página de configuração e 12 do pacote.
2. Build 12.4 com 0 avisos e 0 erros; `dist/MediaBar-12.4.0.zip` na versão 3.0.4.0.
3. `JellyfinTeste`: instalar a 3.0.4.0 ao lado da 3.0.3.0 (sem apagar a antiga), reiniciar, conferir injeção, asset, página de configuração e os endpoints com `curl` (401/404/200).
4. ETag real: obter o `ETag`, pedir de novo com lista, `W/` e `*`, conferir 304; com valor errado, 200.
5. Produção: instalar a 3.0.4.0 só com pedido do dono; guardar a pasta antiga em backup e validar depois do restart.

## 7. Riscos e limites

- O sanitizador é uma allowlist conservadora. SVGs muito exóticos (texto, filtros, imagens embutidas) perdem esses elementos. Os ícones padrão e a maioria dos logos de path continuam. Se o SVG ficar sem desenho, o padrão permanece.
- A validação de versão é conservadora: refs com `@`, `~`, `^`, `:` ou espaços não vão para o CDN; o asset embutido assume. Isso é intencional.
- `WebConfig` autenticado continua acessível a qualquer usuário logado. Não há segredo ali; o SVG é sanitizado no cliente.
- A rota `Avatar/List` removida não é usada pelo File Transformation 3.0.3.0. Se alguém tiver um cliente externo antigo batendo nela, deixa de funcionar; não há registro disso no projeto.
- O trailer real e a biblioteca de produção não entram neste ciclo.

## 8. Execução

### 8.1 Testes

- Linha de base antes da mudança: 59 verificações (25 C#, 15 de navegador, 7 da configuração, 12 do pacote).
- Depois da mudança: 77 verificações passando.
  - 39 checks C# (`tests/plugin-checks/Program.cs`), incluindo ETag, versão nula/inválida, escape e reflexão dos endpoints.
  - 15 cenários de navegador (`tests/auto-advance.test.mjs`).
  - 11 cenários da página de configuração (`tests/config-page.test.mjs`), incluindo SVG seguro, SVG perigoso, SVG sem desenho e chave herdada.
  - 12 casos do pacote (`tests/packaging.test.sh`).
- Build 12.4: 0 avisos, 0 erros. Build 10.11: 0 avisos, 0 erros (a validação de versão e o `[Authorize]` compilam no net9.0).
- Revisão: segunda passada manual sobre o diff; o subagente independente não abriu por limite de uso da conta.
- Mutações: 8 de 8 pegas.
  1. ETag por igualdade simples: lista, fraco e curinga falham.
  2. `WebConfig` sem `[Authorize]`: o check de reflexão falha.
  3. `Avatar/List` de volta: o check de reflexão falha.
  4. `VersionString` sem guard de nulo: o teste de versão nula falha.
  5. Base da URL sem escape: o teste de aspas falha.
  6. SVG com validação só de prefixo: o cenário de SVG perigoso falha.
  7. `in` no lugar de `hasOwnProperty`: a chave `constructor` falha.
  8. `use` sem alvo não removido: o cenário de SVG perigoso falha.

### 8.2 Pacote e release

- `dist/MediaBar-12.4.0.zip` na versão `3.0.4.0`, `targetAbi 12.4.0.0`, `autoUpdate: false`.
- sha256 do zip de release: `83f160ecbe6c549947bad48953acc4d2400cb450709f9e529395c8f241f09710` (o timestamp do `meta.json` muda a cada build; a DLL tem hash fixo).
- sha256 da DLL: `0ad5656154771182c3b55319057c6dfe3d981254f90e5caaeabec53a0bfa2ce6`.
- Três arquivos no zip: DLL, `meta.json` e `logo.png`.
- Release: https://github.com/iMund/jellyfin-plugin-media-bar/releases/tag/v3.0.4.0
- Asset publicado em `https://github.com/iMund/jellyfin-plugin-media-bar/releases/download/v3.0.4.0/MediaBar-12.4.0.zip`; o hash do asset na release confere com o zip local.
- Commits: `f1334fc` (código, testes e plano) e `c39bb46` (README e status do plano), enviados para `main`; tag `v3.0.4.0` enviada.

### 8.3 JellyfinTeste

- `MediaBar_3.0.4.0` instalado em `~/.var/app/org.jellyfin.JellyfinServer/data/jellyfin/plugins/MediaBar_3.0.4.0`.
- A pasta antiga `MediaBar_3.0.3.0` foi movida para `/tmp/MediaBar_3.0.3.0.bak`; nada foi apagado.
- Plugin carregado: `Media Bar 3.0.4.0`.
- `/web/index.html` contém `window.MediaBarConfig` e `slideshowpure.js`.
- `/MediaBar/slideshowpure.js?v=3.0.4.0` responde 200 `text/javascript`.
- `GET /MediaBar/WebConfig` anônimo: 401.
- `POST /MediaBar/Avatar/List` anônimo: 404.
- `/web/avatars/list.txt` com `UseAvatarsFile=true`: 404 esperado; a barra usa a biblioteca.
- ETag real: exato 304, lista 304, `W/` 304, `*` 304, diferente 200; `Cache-Control` continua `public, max-age=31536000, immutable`.

### 8.4 Produção

- Container `jellyfin` em `tavares@192.168.3.251`, Jellyfin 12.4.0.
- Zip copiado da release local conferido por sha256 no servidor antes de extrair: `83f160ec...f09710`.
- Container parado, `MediaBar_3.0.3.0` movida para `/srv/docker/jellyfin/config/plugins-backup/MediaBar_3.0.3.0-20261207-102747` e `MediaBar_3.0.4.0` extraída em `/srv/docker/jellyfin/config/plugins/MediaBar_3.0.4.0`. Nada foi apagado.
- DLL instalada confere com o hash da release: `0ad56561...bfa2ce6`.
- Log: `Loaded plugin: Media Bar 3.0.4.0`, sem erro nem aviso do plugin.
- `/web/index.html` contém `window.MediaBarConfig` e `src="../MediaBar/slideshowpure.js?v=3.0.4.0"`.
- `/MediaBar/slideshowpure.js?v=3.0.4.0`: 200 `text/javascript`; `/MediaBar/slideshowpure.css?v=3.0.4.0`: 200 `text/css`; arquivo inexistente: 404.
- `GET /MediaBar/WebConfig` anônimo: 401. `POST /MediaBar/Avatar/List` anônimo: 404.
- ETag real `"6BBA2B7B...D88017D"`: exato 304, em lista 304, `W/` 304, `*` 304, diferente 200.
- O servidor só aceita a medição por `127.0.0.1:8096`; a porta 8096 não responde pela rede da minha máquina (bloqueio de rede, não do plugin).
- Rollback, se precisar: parar o container, remover `MediaBar_3.0.4.0`, mover `MediaBar_3.0.3.0-20261207-102747` de volta para `plugins/MediaBar_3.0.3.0` e iniciar o container.

### 8.5 Teste da barra com itens

- A barra automática só mostra filme ou série não visto, com sinopse e com logo. Depois da limpeza da biblioteca, se sobraram só itens vistos ou sem logo, ela fica vazia por desenho.
- Para testar sem mexer na biblioteca: criar playlist com 2–3 itens que tenham logo, desligar “Use physical avatars file” e preencher “Avatars Playlist”. Recarregar a home com `Ctrl+Shift+R`.
- Para voltar ao normal: apagar o nome da playlist e ligar a opção de novo.

### 8.6 Pendências

- Teste visual da barra com itens reais fica com o dono; a biblioteca de teste não tem itens elegíveis.
- A revisão independente por subagente não abriu por limite de uso da conta; foi feita uma segunda passada manual sobre o diff.
