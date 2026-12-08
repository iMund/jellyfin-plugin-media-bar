# Layout por aparelho (Parte 5)

Status: aprovado em 08/12/2026, com Classic liberado em celulares e tablets.
Versão: 3.4.0.0. A 3.3.0.0 já foi publicada; este ciclo não faz commit, push nem
release.

## 1. O que foi pedido

- Aba Layout com três opções:
  - **Default layout on computers**
  - **Default layout on phones and tablets**
  - **Let each user choose their own layout**, ligada por padrão
- A lista de layouts é a mesma nos dois tipos de aparelho: Classic, Marquee e
  Plate.
- O tipo de aparelho vem do Jellyfin (`layout-mobile`, `layout-desktop`,
  `layout-tv`), não do user agent.
- A trava vale no servidor: com a escolha do usuário desligada, ninguém muda o
  layout pelo navegador.
- A escolha guardada é ignorada enquanto a trava está ligada, mas não é apagada.
- A migração mantém o marquee e a escolha do usuário ligada.
- TV usa o padrão de computadores; não existe campo separado para TV.
- Entregar este plano e o mockup `planos/mockup-aba-layout.html`; só implementar
  depois do ok do dono.

## 2. Como está hoje

| Peça | Onde | Comportamento atual |
|---|---|---|
| Layout do slideshow | `CONFIG.layout` em `slideshowpure.js` | Padrão `"marquee"`; valores `classic`, `marquee`, `plate` |
| Escolha do usuário | `localStorage` chave `mediabar.config` | `applyConfig(readStoredConfig())`; a escolha vence o padrão |
| Painel do slideshow | `SettingsPanel.FIELDS` | Campo `Layout` com Plate, Marquee e Classic |
| Classes aplicadas | `SlideUtils.getOrCreateSlidesContainer()` | Liga `layout-plate` / `layout-marquee` no `#slides-container` e `sspure-plate` / `sspure-marquee` no `<html>` |
| Leitura do layout | `isPlateLayout()` / `isMarqueeLayout()` | Lê `CONFIG.layout` |
| Configuração do servidor | `WebConfig` em `PluginConfiguration.cs` | Não tem nenhum campo de layout |
| Config injetada | `window.MediaBarConfig` | `WebConfig` serializado; `applyConfig` já entende `lock` e `lockApplied` |
| Tipo de aparelho | `layoutManager.js` do Jellyfin | Adiciona `layout-mobile`, `layout-desktop` ou `layout-tv` no `<html>` |
| Aba de administração | `ConfigPage` e `config.html` | Abas General, Web Config e Trending |

O `layoutManager.js` do Jellyfin escolhe a classe pelo modo de exibição, não
pelo tamanho da tela. Um computador que o usuário colocou em “mobile” no
Jellyfin recebe `layout-mobile`; um tablet em modo desktop recebe
`layout-desktop`. Isso é proposital: a regra segue o Jellyfin, não uma
adivinhação pelo navegador.

## 3. Regra de decisão

Valores padrão propostos:

| Campo | Padrão | Aceita |
|---|---|---|
| `LayoutDesktop` | `marquee` | `classic`, `marquee`, `plate` |
| `LayoutMobile` | `marquee` | `classic`, `marquee`, `plate` |
| `AllowUserLayout` | `true` | `true`, `false` |

O marquee é o padrão de hoje. Quem já usa o plugin continua no marquee, e quem
já escolheu outro layout continua com a escolha.

Precedência, do mais forte para o mais fraco:

| Situação | Layout efetivo |
|---|---|
| Trava do servidor ligada (`AllowUserLayout = false`) | Padrão do aparelho |
| Escolha guardada válida | Escolha guardada |
| Sem escolha, ou escolha inválida | Padrão do aparelho |
| Classe do Jellyfin ausente | Padrão de computador |
| Classe muda em runtime | Recalcula e reaplica |

Regras:

- **Celular e tablet:** `classic`, `marquee` e `plate`, a mesma lista do
  computador. O dono testou o Classic no celular e o toque funciona.
- **Computador:** `classic`, `marquee` e `plate`.
- **TV:** usa o padrão de computador. Não existe campo de TV.
- **Escolha inválida:** qualquer valor fora dos três vira padrão do aparelho.
- **Sem escolha:** o padrão do aparelho vale. Não gravamos um layout no
  `localStorage` só por abrir a página.
- **Trava:** o padrão do aparelho vence qualquer escolha guardada, URL ou
  mudança feita em runtime. A escolha guardada não é apagada.

## 4. Desenho

### 4.1 Servidor

`WebConfig` ganha três propriedades:

```csharp
public string LayoutDesktop { get; set; } = "marquee";
public string LayoutMobile { get; set; } = "marquee";
public bool AllowUserLayout { get; set; } = true;
```

Os nomes são os mesmos no XML, na API e no `window.MediaBarConfig`.

Normalização no servidor, para a configuração antiga e para quem chamar a API
direto:

- `LayoutDesktop`: aceita `classic`, `marquee`, `plate`; qualquer outro valor
  vira `marquee`.
- `LayoutMobile`: aceita `classic`, `marquee`, `plate`; qualquer outro valor
  vira `marquee`. É a mesma lista do computador.
- `AllowUserLayout`: booleano; ausente em XML antigo é `true` pelo inicializador
  da propriedade.
- A normalização fica nas propriedades: roda no XML antigo, no JSON da API e no
  salvamento, sem depender de uma chamada extra. Valor inválido não derruba o
  plugin nem deixa o layout vazio.
- Não existe rota nova. O `GET MediaBarPlus/WebConfig` e a injeção continuam
  com a mesma rota e o mesmo formato, só com os três campos novos.

Quando `AllowUserLayout` é `false`, a injeção acrescenta ao JSON:

```json
"lock": ["layout"]
```

O `applyConfig` que já existe lê esse `lock`, marca `layout` como travado e
ignora a escolha do `localStorage`, a URL e o `setConfig` do painel. É a mesma
trava que o plugin já usa para outros campos do servidor.

Quando `AllowUserLayout` é `true`, o `lock` não é enviado e a escolha do usuário
continua valendo.

### 4.2 Navegador

O padrão `CONFIG.layout` passa de `"marquee"` para `"auto"`. `auto` é um valor
interno que significa “não há escolha do usuário”; não aparece no painel nem na
administração.

```js
const CONFIG = {
  layout: "auto",
  layoutDesktop: "marquee",
  layoutMobile: "marquee",
  allowUserLayout: true,
  // ...
};
```

`CONFIG_RULES` aceita `"auto"` em `layout`; os três layouts em
`layoutDesktop` e em `layoutMobile`; e booleano em `allowUserLayout`. Os três
campos do servidor são aplicados e travados pelo caminho que já existe
(`applyConfig(window.MediaBarConfig, { trusted: true, sentinel: -1, lockApplied: true })`).

`LayoutPolicy` novo, com a regra de decisão em um só lugar:

```js
device() {
  if (document.documentElement.classList.contains("layout-mobile")) {
    return "mobile";
  }
  return "desktop"; // layout-desktop, layout-tv ou classe ausente
}

allowed(layout) {
  return layout === "classic" || layout === "marquee" || layout === "plate";
}

current() {
  const device = this.device();
  const serverDefault = device === "mobile"
    ? CONFIG.layoutMobile
    : CONFIG.layoutDesktop;

  if (CONFIG.allowUserLayout &&
      CONFIG.layout !== "auto" &&
      this.allowed(CONFIG.layout)) {
    return CONFIG.layout;
  }

  return this.allowed(serverDefault) ? serverDefault : "marquee";
}
```

`LayoutPolicy.refresh()` calcula o layout efetivo, aplica as classes e, se o
valor mudou desde a última aplicação, remonta o slide. Ele roda:

- depois das camadas de configuração (`SlideshowConfig`, `MediaBarConfig`,
  `localStorage`, URL);
- quando `setConfig` muda `layout`;
- quando o painel reseta;
- quando a classe de layout do `<html>` muda.

Aplicação:

- `getOrCreateSlidesContainer()` usa `LayoutPolicy.current()` no lugar de
  `CONFIG.layout`.
- `isPlateLayout()` e `isMarqueeLayout()` usam `LayoutPolicy.current()`.
- `LayoutPolicy.applyClasses()` centraliza as classes `layout-plate`,
  `layout-marquee`, `sspure-plate` e `sspure-marquee`.
- `LayoutPolicy` é exportado em `window.slideshowPure`, como `PageBackdrop` e
  `isHomeVisible`, para o teste e para depuração.
- Se o layout efetivo mudou, o plugin faz o mesmo reset estrutural que já faz
  ao mudar `layout` pelo painel: `resetSlideshowState()` e `bootstrap()`. O
  slide é remontado com a estrutura certa (marquee, plate ou classic).
- Se o layout efetivo não mudou, nada é remontado.
- `layout` sai de `STRUCTURAL_CONFIG_KEYS`: a remontagem por layout fica só na
  política, para `setConfig` não remontar duas vezes. Se outra chave estrutural
  mudar junto, o reset é compartilhado e roda uma vez.
- `setConfig` chama `LayoutPolicy.refresh()` logo depois de `applyConfig`, antes
  de qualquer outro reset estrutural.

Observador do tipo de aparelho:

- `MutationObserver` no atributo `class` do `<html>`.
- Compara o tipo anterior com o novo (`mobile` / `desktop`). O plugin escreve
  `sspure-*` no mesmo `<html>`; comparar só o tipo evita laço.
- Reavalia no máximo uma vez a cada 250 ms.
- Se uma troca de classe chegar durante um reset, espera o reset terminar e
  aplica a última; não dispara dois bootstraps ao mesmo tempo.
- Se a classe do Jellyfin ainda não existir na primeira carga, usa computador e
  reavalia quando a classe aparecer. Isso evita depender da ordem de carregamento
  do `layoutManager.js`.

Painel do slideshow:

- O campo `Layout` mostra o layout efetivo.
- Opções Plate, Marquee e Classic, as mesmas no computador e no celular.
- Com a trava do servidor, o campo fica desabilitado e mostra o aviso que já
  existe: “Set by your server administrator”.
- Se o tipo de aparelho mudar com o painel aberto, o valor efetivo é
  sincronizado.
- O botão “Reset to server defaults” limpa as escolhas locais, inclusive o
  layout, e volta ao padrão do aparelho. A trava do servidor, sozinha, nunca
  apaga a escolha.

### 4.3 Aba Layout na administração

Nova aba entre Web Config e Trending:

- **Layout** / “Per device” no menu.
- Cartão **Layout**, com uma frase de apoio: “Choose the default layout for each
  kind of device. Jellyfin tells the bar whether it is on a computer, a phone or
  tablet, or a TV.”
- **Default layout on computers**: select com Plate, Marquee, Classic; padrão
  Marquee.
  - Ajuda: “Used when a user has no saved layout, or when user choice is off.
    TVs use this layout.”
- **Default layout on phones and tablets**: select com Plate, Marquee e Classic;
  padrão Marquee.
  - Ajuda: “The same layouts as computers. Jellyfin decides the device mode; the
    browser is not guessed.”
- **Let each user choose their own layout**: interruptor ligado por padrão.
  - Ajuda: “When on, a saved choice wins over the default. When off, everyone
    uses the device default. Saved choices are kept and apply again when you
    turn this back on.”
- Um cartão **What each device gets** com três linhas: computer, phone/tablet,
  TV. A linha da TV mostra o valor de computadores.
- Um aviso quando a escolha está desligada: “User choices are ignored while this
  is off. They are kept on the device and apply again when you turn it back on.”

Textos exatos em inglês, como os outros campos do plugin. Nada de emoji.

### 4.4 Migração e compatibilidade

| Caso | Resultado |
|---|---|
| Config 3.3 sem os campos novos | `marquee`, `marquee`, `true`; a chave do Seerr no arquivo próprio continua valendo |
| `localStorage` antigo com `layout: "marquee"` | Continua marquee; escolha preservada |
| `localStorage` antigo com `layout: "plate"` | Continua plate; escolha preservada |
| `localStorage` antigo com `layout: "classic"` | Classic nos dois tipos de aparelho; escolha preservada |
| Servidor antigo, JS novo | Campos ausentes usam os padrões; comportamento antigo preservado |
| Servidor novo, JS antigo preso a uma versão | O JS antigo ignora os campos novos, mas entende o `lock`; a escolha guardada fica travada, porém o padrão por aparelho não é aplicado |
| `CONFIG.layout` com `"auto"` | Não é escolha; usa o padrão do aparelho |
| Botão de reset do painel | Limpa a escolha e volta ao padrão do aparelho |

Não há mudança na versão do `localStorage` (`STORED_CONFIG_VERSION` continua 1):
a chave `layout` antiga continua válida. A chave `auto` é só o padrão interno.

## 5. Arquivos

| Arquivo | Mudança |
|---|---|
| `src/Jellyfin.Plugin.MediaBar/Configuration/PluginConfiguration.cs` | Três propriedades em `WebConfig`, com normalização no setter |
| `src/Jellyfin.Plugin.MediaBar/Helpers/TransformationPatches.cs` | Acrescentar `lock: ["layout"]` quando a escolha estiver desligada |
| `src/Jellyfin.Plugin.MediaBar/Configuration/config.html` | Aba, campos e textos |
| `slideshowpure.js` | `CONFIG`, `CONFIG_RULES`, `LayoutPolicy`, observador, painel, `ConfigPage`, `setConfig` |
| `slideshowpure.css` | Nenhuma regra nova prevista; reaproveita o painel e a aba atuais |
| `tests/plugin-checks/Program.cs` | Testes C# de configuração, normalização e injeção |
| `tests/config-page.test.mjs` | Testes da aba Layout |
| `tests/layout-policy.test.mjs` | Novo teste do tipo de aparelho, precedência, trava, migração e runtime |
| `empacotar.sh`, `Jellyfin.Plugin.MediaBar.csproj`, `AssemblyInfo.cs`, `README.md` | Versão e documentação |

Mesmo nome “Media Bar Plus”, mesmo GUID, mesma DLL, mesmas rotas e mesma pasta
de dados.

## 6. Testes antes do código

Sequência: escrever os testes, rodar e ver falhar pelo motivo certo, depois
implementar. Nenhum teste antigo muda, exceto os números de versão listados na
seção 11.

### 6.1 C#

| Teste | Prova | Mutação que tem de falhar |
|---|---|---|
| `config 3.4 tem layout padrao` | `marquee`, `marquee`, `true` | trocar um padrão |
| `config 3.3 sem layout usa padroes` | XML antigo carrega com os três padrões e a chave do Seerr continua | remover inicializador; tratar ausente como vazio |
| `layout mobile aceita classic` | `classic` passa; `""` e `"bogus"` viram `marquee` | rejeitar classic no celular |
| `layout desktop normaliza` | `PLATE` vira `plate`; `classic` e `marquee` passam; inválido vira marquee | não normalizar maiúsculas; aceitar vazio |
| `allow user layout padrao true` | XML antigo e JSON sem o campo resultam em `true` | inverter o padrão |
| `patch inclui os tres campos` | JSON injetado tem `LayoutDesktop`, `LayoutMobile`, `AllowUserLayout` | omitir um campo |
| `patch trava layout quando escolha desligada` | `lock` contém `layout` | não enviar `lock`; enviar `lock` vazio |
| `patch nao trava quando escolha ligada` | não existe `lock` | enviar `lock` sempre |
| `patch nao vaza segredo` | JSON não tem a chave do Seerr | incluir o segredo |

### 6.2 Página de configuração

| Teste | Prova |
|---|---|
| `aba layout carrega os tres campos` | aba existe, ordem, selects e interruptor com os valores do servidor |
| `aba layout usa padroes quando faltam campos` | API antiga sem os campos mostra `marquee`, `marquee`, ligado; não mostra `"undefined"` |
| `aba layout oferece os tres nos dois selects` | computador e celular têm exatamente Classic, Marquee e Plate |
| `salvar guarda os campos de layout` | payload leva os três valores e preserva SVGs e o resto |
| `aba layout mantem os textos` | rótulos e ajudas exatos |

### 6.3 Política de layout

Teste em Chromium headless, como `page-backdrop.test.mjs` e `zoom.test.mjs`.
Cada cenário monta o `<html>` com a classe do Jellyfin e um `localStorage`
opcional, carrega o `slideshowpure.js` real e lê as classes aplicadas.

| Teste | Prova |
|---|---|
| `computador sem escolha usa padrao do servidor` | `layout-desktop` + `LayoutDesktop=plate` → plate |
| `celular sem escolha usa padrao do celular` | `layout-mobile` + `LayoutDesktop=plate` + `LayoutMobile=marquee` → marquee |
| `tv usa padrao de computador` | `layout-tv` + `LayoutDesktop=plate` → plate |
| `sem classe usa computador` | nenhuma classe → `LayoutDesktop` |
| `escolha guardada vence` | `localStorage.layout=plate`, escolha ligada, padrão marquee → plate |
| `classic guardado no celular vale` | `layout-mobile`, `localStorage.layout=classic` → classic; `localStorage` continua classic |
| `trava ignora escolha guardada` | `AllowUserLayout=false`, `localStorage.layout=plate`, padrão marquee → marquee; `localStorage` intacto |
| `trava bloqueia mudanca em runtime` | `setConfig({layout:"plate"})` não muda o efetivo nem o `localStorage` |
| `trava bloqueia URL` | `?ss_layout=plate` com trava → padrão do aparelho |
| `migracao 3.3 mantem marquee` | `localStorage` com `layout=marquee`, servidor sem campos → marquee e escolha ligada |
| `servidor antigo sem campos` | sem os três campos → marquee, marquee, escolha ligada |
| `auto nao e escolha` | `layout=auto` → padrão do aparelho |
| `troca de classe em runtime` | começa desktop, vira mobile → padrão mobile; slide é remontado |
| `escrita sspure nao laco` | mudar só `sspure-*` não remonta o slide |
| `painel oferece os tres nos dois tipos` | opções Classic, Marquee e Plate no computador e no celular |
| `painel travado mostra aviso` | campo desabilitado e nota “Set by your server administrator” |
| `reset volta ao padrao do aparelho` | escolha apagada, efetivo = padrão do servidor |
| `user agent nao decide` | UA de iPhone com `layout-desktop` → desktop; UA de desktop com `layout-mobile` → mobile |

### 6.4 Pacote

- Versão 3.4.0.0 em `csproj`, `AssemblyInfo.cs`, `empacotar.sh`, README e
  `meta.json`.
- Mesmo GUID `9d98372c-f86d-4053-b058-403201e4484b`, mesmo nome e mesma DLL.
- Zip em `dist/` com MD5, SHA256 e os números das suítes.

## 7. Mutações

| Mutação | Teste que derruba |
|---|---|
| trocar `LayoutMobile` padrão para classic | `config 3.4 tem layout padrao` |
| rejeitar classic no celular | `layout mobile aceita classic`, `classic guardado no celular vale` |
| não normalizar ao salvar | `layout desktop normaliza` |
| inverter `AllowUserLayout` padrão | `allow user layout padrao true` |
| não enviar `lock` com escolha desligada | `trava ignora escolha guardada` |
| enviar `lock` com escolha ligada | `escolha guardada vence` |
| mapear TV para mobile | `tv usa padrao de computador` |
| mapear classe ausente para mobile | `sem classe usa computador` |
| ler `navigator.userAgent` | `user agent nao decide` |
| usar `CONFIG.layout` direto em vez da política | `trava ignora escolha guardada` |
| apagar `localStorage` ao travar | `trava ignora escolha guardada` |
| tratar `auto` como layout | `auto nao e escolha` |
| não observar a classe do `<html>` | `troca de classe em runtime` |
| observar o próprio `sspure-*` e remontar | `escrita sspure nao laco` |
| esconder Classic no celular | `painel oferece os tres nos dois tipos` |
| salvar sem os campos de layout | `salvar guarda os campos de layout` |
| carregar campo ausente como `undefined` | `aba layout usa padroes` |
| resetar sem limpar a escolha | `reset volta ao padrao do aparelho` |

## 8. Medição e validação

Antes do código, uma medição curta no Chromium para provar o que falta hoje:

- com `layout-mobile` e `localStorage.layout=plate`, o plugin atual pinta plate;
- com `layout-tv` e `localStorage.layout=classic`, pinta classic;
- não existe campo de servidor nem trava.

Depois, a mesma medição com o código novo, em cinco cenários: computador,
celular, TV, sem classe e classe trocada em runtime. Registrar no plano:

- classe do `<html>`, classes do `#slides-container`, `CONFIG.layout` e layout
  efetivo;
- se o slide foi remontado quando o layout mudou;
- se o `localStorage` ficou byte a byte igual nos cenários de trava;
- tempo de uma carga e de uma troca de classe (meta: sem travar a página;
  registrar o número, não inventar limite).

O teste de Chromium prova o comportamento. A validação em Jellyfin real, com
telefone e TV de verdade, fica para depois da implementação e precisa do
ambiente do dono.

### 8.1 Medição feita (08/12/2026)

Antes, com o JS da 3.3 (`HEAD` `2a64807`):

| Cenário | Layout efetivo | Classes do container |
|---|---|---|
| `layout-mobile` + `localStorage.layout=plate` | plate | `layout-plate` |
| `layout-mobile` + `localStorage.layout=classic` | classic | nenhuma |
| `layout-tv` + `localStorage.layout=classic` | classic | nenhuma |
| `layout-tv` sem escolha | marquee | `layout-marquee` |

Não existia `LayoutPolicy`, campo de servidor nem trava; `CONFIG.layout` era
`marquee` por padrão.

Depois, com a 3.4.0.0:

| Cenário | Aparelho | Layout efetivo | Classes do container |
|---|---|---|---|
| `layout-desktop`, padrão plate | desktop | plate | `layout-plate` |
| `layout-mobile`, padrão marquee | mobile | marquee | `layout-marquee` |
| `layout-tv`, padrão plate | desktop | plate | `layout-plate` |
| sem classe, padrão plate | desktop | plate | `layout-plate` |
| `layout-mobile` + classic guardado | mobile | classic | nenhuma |
| `layout-mobile` + plate guardado + trava | mobile | marquee | `layout-marquee` |

- `CONFIG.layout` fica em `"auto"` enquanto não há escolha; a escolha guardada
  em `localStorage` continua intacta nos cenários de trava.
- Carga até o container montado no headless: 69,8 ms a 241,2 ms (primeira carga,
  sem cache quente).
- Troca de classe `layout-desktop` → `layout-mobile`: o container antigo saiu em
  256,5 ms e o slide foi remontado; o novo container ficou com as classes de
  celular.
- O observador reavalia no máximo a cada 250 ms; a troca medida inclui esse
  intervalo.

## 9. Riscos e limites

- **Classe atrasada:** se o `layoutManager.js` ainda não rodou, o plugin usa
  computador e reavalia quando a classe aparecer. Pode haver uma troca visível
  na primeira carga; o observador corrige.
- **Classe é modo, não hardware:** um tablet em modo desktop recebe o padrão de
  computador; um computador em modo mobile recebe o de celular. É a regra pedida.
- **Trava só na próxima carga:** mudar “Let each user choose” no servidor não
  empurra a mudança para uma aba já aberta; é preciso recarregar a home. Não há
  websocket para configuração.
- **JS antigo preso:** se o admin fixar uma versão antiga do JS, os campos novos
  não são entendidos; o `lock` funciona, mas o padrão por aparelho não. A versão
  embutida (padrão) não tem esse problema.
- **Uma escolha por navegador:** a escolha não é sincronizada entre aparelhos
  nem guardada no servidor. É o comportamento atual.
- **Classic no celular:** é o mesmo layout do computador, sem versão própria para
  toque; o dono testou o toque e aprovou.
- **Reset explícito:** o botão “Reset to server defaults” apaga a escolha local.
  A trava sozinha nunca apaga.
- **Testes de versão:** os testes que fixam a versão atual precisam do mesmo
  ajuste numérico feito no ciclo 3.3.0.0. Nenhuma regra deles muda.

## 10. O que fica de fora

- Layout automático por largura de tela; a fonte é o Jellyfin.
- Campo separado para TV.
- Escolha por usuário guardada no servidor.
- Sincronizar a escolha entre navegadores.
- Mudar o visual de classic, marquee ou plate.
- Refazer a tela de configuração inteira.
- Teste em Jellyfin real, telefone e TV (fica para a implementação).

## 11. Decisões do dono (08/12/2026)

1. **Celular e tablet:** a mesma lista do computador (Classic, Marquee e Plate).
   O dono testou o Classic no celular e o toque funciona.
2. **TV:** usa o mesmo padrão de computadores, sem campo próprio.
3. **Trava:** com a escolha desligada, o padrão do aparelho vence e a escolha
   guardada fica no navegador, sem ser apagada. Só o “Reset to server defaults”
   apaga.
4. **Aba e textos:** Layout entre Web Config e Trending, com os rótulos e as
   ajudas da seção 4.3.
5. **Painel do usuário:** as mesmas três opções em qualquer aparelho; o campo
   mostra o layout efetivo.
6. **Versão 3.4.0.0:** sobe a versão e atualiza só os números dos testes de
   versão/metadata que já existem.

Ordem da implementação: testes falhando, servidor, navegador, página de
configuração, suíte inteira, mutação, carga, revisão do diff e revisão de
segurança. Sem commit, push ou release neste ciclo.

## 12. Resultado (3.4.0.0)

- C#: 342 verificações, 0 falhas (`tests/plugin-checks`).
- JS: 115 testes, 0 falhas (48 da página de configuração, 19 da política de
  layout, 48 de trending/auto-advance/zoom/fundo).
- Pacote: 18 testes, 0 falhas.
- Mutações: 20 de 20 derrubaram o teste esperado. As duas que passaram na
  primeira passada acharam testes fracos (a escolha guardada não era conferida
  antes da carga, e a mutação do `auto` estava incompleta); os testes foram
  reforçados e as duas passaram a falhar.
- Carga: 10/10 execuções C# (342 verificações cada) e 5/5 execuções JS
  (115 testes cada).
- Revisão do diff e de segurança: feitas em passadas separadas, relendo o diff
  do zero; sem achado. O `lock` continua vindo só da injeção confiável do
  servidor e a chave do Seerr não entra no JSON.
- Zip: `dist/MediaBarPlus-12.0.0.zip`, 120.063 bytes, MD5
  `c0e7f7f99e265bd0c535b1828ca67156`, SHA256
  `4ba5b58368e8a1eb38d5eefcb69e0324a864d6e2f3b451ed73271eaba4827157`;
  `meta.json` e DLL em 3.4.0.0, mesmo GUID, mesmo nome e mesma DLL.
- Testes antigos alterados: só os números de versão e a contagem de abas
  (3 → 4), porque a aba Layout é nova.
- Publicação em 08/12/2026: ver seção 14.

## 13. Validação do dono (08/12/2026)

Jellyfin 12 limpo, atualização 3.3.0.0 → 3.4.0.0 pelo catálogo com o zip de
MD5 `c0e7f7f99e265bd0c535b1828ca67156`, um reinício:

- Só a 3.4.0.0 ficou ativa.
- Configuração do trending e `FetchMissingLogos` mantidos.
- `WebConfig` com `LayoutDesktop=marquee`, `LayoutMobile=marquee` e
  `AllowUserLayout=true`.
- Chave do Seerr intacta no arquivo `0600`, fora do XML e dos logs; rotas
  `Secrets` corretas e usuário comum recebe 403.
- Nenhum erro no log além do aviso esperado de File Transformation ausente.
- Pendente: conferência visual da aba Layout no navegador, pelo dono.

Commit, push e release da 3.4.0.0 autorizados pelo dono em 08/12/2026.

## 14. Publicação (08/12/2026)

- Commit de código, testes e plano: `b0179e5` — “3.4.0.0: layout por aparelho” (12 arquivos).
- Tag anotada `v3.4.0.0` em `b0179e5`, enviada para `origin` junto com `main`.
- Release: https://github.com/iMund/jellyfin-plugin-media-bar/releases/tag/v3.4.0.0
- Asset `MediaBarPlus-12.0.0.zip`, 120.063 bytes; MD5
  `c0e7f7f99e265bd0c535b1828ca67156`, SHA256
  `4ba5b58368e8a1eb38d5eefcb69e0324a864d6e2f3b451ed73271eaba4827157`;
  baixado de volta e conferido byte a byte com o zip testado.
- `manifest.json` com a entrada 3.4.0.0 (checksum MD5, link do asset e changelog).
- Fora do commit: `planos/mockup-aba-layout.html`, `planos/mockup-aba-layout.png`,
  `planos/mockup-painel-moonbase.html` e `planos/mockup-trending.html`.
