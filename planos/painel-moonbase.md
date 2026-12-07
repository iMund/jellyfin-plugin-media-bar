# Painel de configuração com o estilo do Moonbase

Status: proposta visual para aprovação em 07/12/2026. Nada alterado no plugin.
Depende do plano do em alta: `planos/trending-seerr.md` (versão 3.1.0.0).

## 1. Objetivo

Aplicar ao painel do Media Bar o mesmo estilo do painel do Moonbase (plugin `Moonfin-Client/Plugin`), sem copiar o código dele e sem mudar o que a configuração faz. O painel inteiro passa a ter navegação lateral, cartões, interruptores no lugar de caixas e uma barra de salvar fixa. A aba Trending entra nesse mesmo desenho.

## 2. O que foi estudado

Fonte principal, no repositório `Moonfin-Client/Plugin`, branch `master`:

- `Jellyfin/backend/Pages/configPage.html`
  - CSS do painel: linhas 9-1930.
  - Navegação lateral: linhas 112-250 (`.moonfinAdminShell`, `.moonfinAdminNav`, `.moonfinNavItem`).
  - Cartões: linhas 265-278 (`.moonfinTabPanel .verticalSection`).
  - Barra de salvar: linhas 280-299 (`.moonfinSaveBar`).
  - Interruptores: linhas 415-464 (checkbox vira switch).
  - Cabeçalho do painel: linhas 467-482 (`.moonfinPageHead`).
  - Layout responsivo: linhas 373-403 (nav vira barra horizontal abaixo de 800 px).
  - HTML da navegação: linhas 1949-2015.
  - Botão de salvar: linhas 6082-6087.
  - Troca de abas: linhas 6516-6548 (classe `is-active`, painel por `data-tab`).
- `Go/web/host.css`: base do tema escuro do Jellyfin usada pelo painel (fontes, `.emby-input`, `.emby-select`, `.emby-button`, `.checkboxContainer`).

Padrões extraídos:

| Elemento | Moonbase | No Media Bar |
| --- | --- | --- |
| Navegação | coluna de 280 px, presa ao rolar, cartão com borda e raio 14 px | três itens: General, Web Config, Trending |
| Item ativo | fundo azul translúcido e barra azul à esquerda | mesmo |
| Conteúdo | cartões com borda, raio 16 px e fundo translúcido | um cartão por grupo de campos |
| Campos | fundo `#292929`, raio 8 px, foco azul `#00a4dc` | mesmo |
| Caixas de marcar | interruptor azul de 44 × 24 px | mesmo |
| Salvar | barra presa no rodapé, botão azul compacto | mesmo |
| Tipografia | Noto Sans, títulos `#f0f6fc`, texto com 80% de branco, descrições com 50% | mesmo |
| Telas pequenas | navegação vira barra horizontal | mesmo |

## 3. O que muda

### 3.1 `src/Jellyfin.Plugin.MediaBar/Configuration/config.html`

- Substituir as abas horizontais e o `<hr>` pela estrutura do Moonbase:
  - cabeçalho com título e link Help;
  - navegação lateral com o símbolo do logo do Media Bar e o nome, sem subtítulo;
  - conteúdo com cartões;
  - barra de salvar fixa.
- Manter **todos** os ids e `data-id` atuais. Nenhum campo some e nenhum nome de campo muda.
- Manter `#general` e `#web-config` como painéis; acrescentar `#trending`.
- Manter `form.mediaBarConfigurationForm` e `#saveConfig`.
- Os campos escondidos `numMaxMovies` e `numMaxTvShows` continuam no HTML, escondidos, porque o payload e os testes atuais os usam.
- O CSS fica embutido no próprio `config.html`, escopado em `#mediaBarConfigurationPage`. Nada de arquivo novo servido pelo controller.
- Textos em inglês, como o painel atual. Nada de emoji.

### 3.2 `slideshowpure.js`

- `ConfigPage.setupTabs` passa a usar a navegação lateral:
  - itens com `data-tab`, painéis com o mesmo `id`;
  - alterna `is-active` e `style.display` (`block`/`none`), para os testes atuais continuarem valendo;
  - no início, sincroniza o item ativo com o painel visível.
- `ConfigPage.bindSave` e `setSaveEnabled` continuam iguais; o `#saveConfig` é o botão da barra fixa.
- `ConfigPage.load` e `ConfigPage.save` continuam com os mesmos ids e o mesmo payload; os campos do trending entram junto (descrito no plano do em alta).
- Nada de copiar o JS do Moonbase. Só o comportamento de trocar abas, que já existe.

### 3.3 O que não muda

- Endpoints, cache, playlist, biblioteca, trailers e o comportamento da barra.
- O payload salvo, os nomes dos campos e os ids usados pelos testes.
- A chave do Seerr continua só no servidor; o campo é `type=password`.
- Os testes existentes de configuração continuam rodando sem mudança de expectativa.

## 4. Testes

Os testes atuais já cobrem carregar, salvar, bloquear o save antes do load e trocar para a aba Web Config. Eles continuam valendo porque os ids e o `style.display` são preservados.

Testes novos, em `tests/config-page.test.mjs`:

1. A página tem três itens de navegação e três painéis com os ids `general`, `web-config` e `trending`.
2. Clicar em Trending mostra `#trending` com `display: block` e esconde os outros dois.
3. Clicar em General volta para `#general`.
4. O item ativo da navegação é o mesmo do painel visível.
5. A barra de salvar contém o `#saveConfig` e ele fica desabilitado antes do load, como hoje.
6. Os cinco campos do trending existem e são carregados/salvos (detalhado no plano do em alta).
7. O HTML não tem `<script>` inline com lógica de configuração além do necessário; o comportamento continua no `slideshowpure.js`.

Teste de estrutura no C# (`tests/plugin-checks/Program.cs`):

1. O `config.html` embutido contém a navegação com os três `data-tab` e os três painéis.
2. O `config.html` contém o `#saveConfig`.
3. O CSS do painel está escopado em `#mediaBarConfigurationPage` (sem regra global que afete o dashboard).
4. O campo da chave do Seerr é `type=password`.

## 5. Mutações que os testes precisam pegar

1. Trocar o id de um painel: o teste de aba falha.
2. Remover a sincronização do item ativo: o teste 4 falha.
3. Deixar o `#saveConfig` fora do form: o teste de save falha.
4. Mudar o campo da chave para `type=text`: o teste de estrutura falha.
5. Perder um `data-id` antigo: o teste de carregar/salvar falha.
6. Deixar o CSS sem escopo: o teste de estrutura falha.

## 6. Riscos e limites

- O CSS do Moonbase assume tema escuro. O painel do Media Bar também vai assumir; o dashboard atual do Jellyfin é escuro. Em tema claro, o painel pode ficar com contraste estranho. O dono usa tema escuro; se mudar, revisamos.
- O painel do Moonbase é uma página grande, com dezenas de recursos. Vou extrair só o necessário; não vou trazer busca de configuração, categorias recolhíveis, picker de temas nem o JS de sincronização.
- O `config.html` é embutido no DLL; CSS inline aumenta o HTML, mas não cria arquivo novo nem rota nova.
- O Jellyfin 10.11 e o 12.4 têm o mesmo `config.html`; as classes `emby-input`, `emby-select` e `emby-checkbox` existem nas duas versões. O teste real confirma.
- O visual não é testável por unidade; os testes garantem a estrutura e o comportamento. A conferência final é no `JellyfinTeste`, com screenshot.

## 7. Mockup

`planos/mockup-painel-moonbase.html`, aberto no painel de revisão.

Ele mostra as três abas e permite clicar na navegação. É só layout; nada foi alterado no plugin.

## 8. Ordem de execução

1. Reescrever `config.html` com a estrutura e o CSS.
2. Adaptar `setupTabs` no `slideshowpure.js`.
3. Rodar a suíte atual; os 77 testes precisam continuar passando.
4. Implementar a aba Trending e o botão de teste junto do plano do em alta.
5. Testar no `JellyfinTeste`, conferir em 12.4 e 10.11, tirar screenshot.
6. Build, pacote e versão 3.1.0.0.

## 9. O que preciso de você

1. Ok no visual do mockup.
2. Se quiser manter o título "Media Bar settings" ou voltar para "Media Bar", me diga.
3. Se quiser a navegação lateral ou prefere as abas horizontais com o restante do estilo, me diga.

## 10. Revisão 1 (07/12/2026)

- A marca usa o símbolo do próprio logo do Media Bar (o retângulo com os dois colchetes, cor `#41d7e0`), não um ícone genérico.
- O subtítulo "Home slideshow" foi removido; fica só o nome "Media Bar".
- O mockup foi atualizado e conferido no navegador.
