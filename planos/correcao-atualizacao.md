# Correção da atualização 3.1.0.0 para 3.1.1.0

## Problema medido pelo dono

Num Jellyfin 12.4 limpo, atualização pelo catálogo da 3.1.0.0 para a 3.1.1.0. Depois de atualizar e reiniciar:

- As duas versões ficam `Active` ao mesmo tempo, em pastas separadas: "Media Bar Plus" 3.1.1.0 e "Media Bar+" 3.1.0.0.
- `GET /MediaBarPlus/Trending` responde 500 por rota duplicada.
- As tarefas falham com `InvalidCastException` de `PluginConfiguration` em `MediaBarPlugin.RefreshOriginalWarning` e em `PluginTrendingConfigurationProvider.get_Current`.
- A configuração foi mantida (TrendingEnabled, URL, período, páginas e chave), o que está certo.

## Causa confirmada no código

1. **A limpeza do Jellyfin compara o nome.** O `DiscoverPlugins` do `PluginManager` só remove a versão antiga quando o `Name` do manifest é igual ao da nova. A troca de "Media Bar+" para "Media Bar Plus" fez a limpeza parar de acontecer.
2. **As duas cópias têm o mesmo assembly e os mesmos tipos.** A 3.1.0.0 e a 3.1.1.0 são `Jellyfin.Plugin.MediaBarPlus.dll`, namespace `Jellyfin.Plugin.MediaBarPlus`, tipo `Jellyfin.Plugin.MediaBarPlus.Configuration.PluginConfiguration`.
3. **O serializador do Jellyfin cacheia por nome completo do tipo.** O `MyXmlSerializer` (`Emby.Server.Implementations/Serialization/MyXmlSerializer.cs`) guarda um `XmlSerializer` por `type.FullName`. O primeiro plugin que carrega a configuração cria o serializador do seu contexto; o segundo recebe o mesmo serializador, que devolve um objeto do primeiro contexto.
4. **O cast do `BasePlugin<T>` falha e o XML é truncado.** O `LoadConfiguration` faz `(TConfigurationType)XmlSerializer.DeserializeFromFile(...)`. No segundo contexto o objeto é do primeiro, o cast falha, o `catch` cria a configuração padrão e chama `SaveConfiguration`. O `SerializeToFile` abre o arquivo com `FileMode.Create` (trunca) e o serializador do primeiro contexto lança `InvalidOperationException` ao serializar o objeto do segundo. O XML fica só com `<?xml version="1.0"?>`.

Reproduzido em `/tmp/opencode/repro-contextos` com as duas DLLs em `AssemblyLoadContext` separados e uma cópia do cache do `MyXmlSerializer`: a antiga carrega a configuração; a nova falha com `InvalidOperationException` e o XML fica `<?xml version="1.0"?>`.

Consequência: não basta capturar a exceção e chamar o `Configuration` do base. O getter trunca o arquivo antes de falhar. A correção tem de preencher o campo do base com um serializador próprio, sem passar pelo `LoadConfiguration`.

## Desenho

### 1. Remover a versão antiga no início do startup

Novo método estático `MediaBarPlugin.RemoveOlderVersions(IPluginManager? pluginManager, ILogger? logger)`:

- Itera uma cópia de `pluginManager.Plugins` (`.ToList()`) para não quebrar se a lista mudar durante a remoção.
- Só considera entradas com o **mesmo `Id`** do plugin (`9d98372c-f86d-4053-b058-403201e4484b`).
- Pula a própria entrada: `ReferenceEquals(entry.Instance, Instance)` ou o mesmo caminho da pasta do `AssemblyFilePath`.
- Normaliza as versões para quatro partes antes de comparar (`3.1.1` vira `3.1.1.0`), porque `Version.Parse("3.1.1") < Version.Parse("3.1.1.0")`.
- Só remove quando `versão da entrada < própria versão` (comparação estrita).
- Nunca remove a própria versão, nunca remove outro Id, nunca remove versão maior.
- Chama `pluginManager.RemovePlugin(entry)` dentro de try/catch por entrada.
- Depois da chamada, confere se a entrada saiu de `pluginManager.Plugins`: se saiu, loga "removed older version ... Restart Jellyfin to finish the update."; se ficou (Windows ou pasta em uso, marcada `Deleted`), loga "marked for removal ... Restart Jellyfin to finish the update.".
- Em exceção, loga o erro com a pasta e "Remove the folder with Jellyfin stopped and restart.".
- Marca `RestartRequired = true` na entrada da própria versão, para o painel mostrar o reinício.
- Antes de remover, se o XML atual for válido, copia para `<xml>.bak`. Se a cópia antiga truncar o XML depois, o backup tem a última configuração boa.
- Varre `ApplicationPaths.PluginsPath` e loga, sem remover, pasta que tenha `Jellyfin.Plugin.MediaBarPlus.dll` e não tenha `meta.json` (o Jellyfin não a remove sozinho).

Chamada na **primeira linha** de `StartupService.ExecuteAsync`, antes de `WarnIfOriginalInstalled` e antes de registrar as transformações.

O `RemovePlugin` do Jellyfin chama `ProcessAlternative`, que pode marcar a versão nova como `Superseded` no manifest e pedir restart; no restart o Jellyfin reativa a maior se não houver sucessora. O log de restart é obrigatório.

### 2. Configuração sem cast direto e sem o cache do Jellyfin

**Construtor do `MediaBarPlugin`:**

```csharp
public MediaBarPlugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer, IServiceProvider serviceProvider)
    : base(applicationPaths, xmlSerializer)
{
    Configuration = LoadConfigurationFromFile();
    Instance = this;
    ServiceProvider = serviceProvider;
}
```

O setter `Configuration` é `protected` no `BasePlugin<T>`. Preencher o campo no construtor faz o getter do base devolver o objeto desta versão sem chamar o `LoadConfiguration` (e sem usar o `MyXmlSerializer` envenenado). O controller genérico de configuração do Jellyfin (`IHasPluginConfiguration.Configuration`) passa a receber o objeto certo.

**`LoadConfigurationFromFile()`** (privado, de instância):

- Tenta ler `ConfigurationFilePath` com um `System.Xml.Serialization.XmlSerializer` próprio, sem o cache do Jellyfin, com `XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }`.
- Se o arquivo não existir, estiver vazio ou falhar (`IOException`, `UnauthorizedAccessException`, `InvalidOperationException`, `XmlException`), tenta `<xml>.bak`.
- Se ambos falharem, devolve `new PluginConfiguration()` **sem gravar nada**.
- Normaliza `WebConfig ??= new WebConfig()` para um XML com `xsi:nil` não derrubar o aviso.

**`GetConfiguration()`** (público, estático): devolve `Instance.Configuration` (o campo já preenchido) e normaliza `WebConfig`. `Instance` nulo devolve `new PluginConfiguration()`. Não chama `LoadConfiguration` e não grava.

**`UpdateConfiguration(BasePluginConfiguration configuration)`:**

- `configuration is not PluginConfiguration` → ignora e retorna (configuração de outra cópia carregada).
- Grava o XML com o serializador próprio, em arquivo temporário na mesma pasta e `File.Move(..., overwrite: true)`, com lock. Antes de substituir, se o XML atual for válido, copia para `.bak`.
- Só depois de gravar com sucesso: `Configuration = typed`, dispara `ConfigurationChanged` e chama `RefreshOriginalWarning`.
- Não chama `base.UpdateConfiguration`, que usaria o `MyXmlSerializer` do Jellyfin.

`RefreshOriginalWarning` passa a usar `GetConfiguration().WebConfig`.

Passam a usar `GetConfiguration()`:

- `MediaBarPlugin.RefreshOriginalWarning`.
- `PluginTrendingConfigurationProvider.Current` (`Services/TrendingService.cs`).
- `MediaBarController.GetWebConfig` (`Controllers/MediaBarController.cs`).
- `TransformationPatches.AvatarsList` (3 acessos, uma variável local) e `TransformationPatches.IndexHtml` (1 acesso).

Nada muda em GUID, DLL, namespace, rotas, id da página, pasta de dados, nome do XML, cache do em alta, nome exibido "Media Bar Plus", owner, versão 3.1.1.0 ou correção do trending.

### 3. Limites

- O controller genérico do Jellyfin usa o `Configuration` do base; com o campo preenchido no construtor, ele recebe o objeto desta versão. O `UpdateConfiguration` do Jellyfin chama o nosso override, que grava com o serializador próprio.
- A cópia antiga (3.1.0.0) já instalada tem o código antigo e pode truncar o XML se rodar antes da remoção. O `.bak` e a leitura no construtor reduzem o estrago; o restart é obrigatório.
- As duas tarefas de startup têm o mesmo nome de tipo; o Jellyfin registra as duas. A antiga pode re-registrar as transformações antigas até o restart. O log pede o restart.

## Testes (escritos antes da correção)

Em `tests/plugin-checks/Program.cs`, com pasta temporária única por teste e limpeza no `finally`:

1. **Configuração lida do XML no construtor, sem o serializador do Jellyfin.** XML com `TrendingUrl`; `FakeXmlSerializer` devolve um `ForeignConfiguration` (simula o cache envenenado). `GetConfiguration().TrendingUrl` é o do XML e `DeserializeCalls == 0`.
2. **Fallback do `.bak`.** XML inválido (`<?xml version="1.0"?>`) e `.bak` válido: o plugin carrega o valor do `.bak`.
3. **Configuração estrangeira é ignorada.** `UpdateConfiguration(new ForeignConfiguration())` não lança e não muda a configuração atual.
4. **Configuração desta versão é salva.** `UpdateConfiguration(new PluginConfiguration { TrendingUrl = ... })` grava no `ConfigurationFilePath`, `GetConfiguration` devolve o valor, o `.bak` tem o valor anterior e o `FakeXmlSerializer` não é usado.
5. **Remove só a versão antiga do mesmo Id.** Lista com 3.1.0.0 e 3.1.1.0 do mesmo Id: `RemovePlugin` chamado só na 3.1.0.0; a 3.1.1.0 continua.
6. **Outro Id não é tocado.** Lista com a própria e uma 3.1.0.0 de outro Id: nada removido.
7. **A própria versão não é removida.** Inclui uma entrada "3.1.1" (três partes) sem `Instance`: a normalização impede a remoção.
8. **Versão maior não é removida.** Lista com a própria e uma 3.1.2.0 do mesmo Id: nada removido.
9. **Startup chama a remoção antes do aviso.** `StartupService.ExecuteAsync` com as duas versões: a 3.1.0.0 é removida e a sequência de chamadas do fake começa com `RemovePlugin` e depois `GetPlugin`.
10. **Provider e `GetWebConfig` usam a configuração do XML.** `PluginTrendingConfigurationProvider.Current.TrendingUrl` e `GetWebConfig()` devolvem o valor do XML.
11. **`IndexHtml` usa a configuração do XML.** Chama `TransformationPatches.IndexHtml` com a configuração do XML e confere que a página gerada contém o `slideshowpure.js` e não lança.
12. **Versão inválida não é removida.** Entrada do mesmo Id com `Manifest.Version` `abc`: `RemoveOlderVersions` não lança e não remove nada (sem versão provada, não mexe na pasta).
13. **A versão nova não vira `Superseded`.** O fake imita o `ProcessAlternative` do Jellyfin: ao remover a antiga `Active`, a nova continua `Active` e o `meta.json` dela não é marcado.
14. **Falha do `RemovePlugin` restaura o status.** Com `RemovePlugin` devolvendo `false`, a antiga volta a `Active`, nada é contado como removido e a nova não ganha `RestartRequired`.

O `FakePluginManager` ganha `Plugins`, `Removed` e `Calls` (sequência de `RemovePlugin`/`GetPlugin`). O `FakeXmlSerializer` ganha `DeserializeResult`, `DeserializeCalls` e `SerializeCalls`. `ForeignConfiguration : BasePluginConfiguration` simula a configuração de outro contexto.

## Mutações

Cada uma tem de derrubar pelo menos um teste:

- Remover `Configuration = LoadConfigurationFromFile();` do construtor.
- Remover a tentativa do `.bak` no `LoadConfigurationFromFile`.
- Trocar `is not PluginConfiguration` por `is not BasePluginConfiguration` no `UpdateConfiguration`.
- Trocar `SaveConfigurationToFile(typed)` por `base.UpdateConfiguration(typed)`.
- Trocar `entryVersion >= ownVersion` por `<=`.
- Remover a comparação de `Id`.
- Remover a normalização de versão (`version = parsed`).
- Tratar versão inválida como removível (`return true`).
- Remover a proteção que impede a versão nova de virar `Superseded`.
- Tratar falha do `RemovePlugin` como sucesso.
- Remover a chamada de `RemoveOlderVersions` da primeira linha do `StartupService`.

## Autocrítica

- **Por que preencher o campo no construtor?** Porque o getter do base chama o `LoadConfiguration` que usa o `MyXmlSerializer` cacheado e trunca o XML antes de falhar. Preencher o campo com um serializador próprio evita o getter problemático e mantém o contrato do `IHasPluginConfiguration` para o controller genérico.
- **Por que não ler o XML a cada chamada?** Porque o campo em memória é a fonte da verdade do `BasePlugin` e o `UpdateConfiguration` o atualiza; ler sempre duplicaria a leitura e o custo.
- **Por que não usar reflection no `_configuration`?** O setter protegido existe e é API da classe base; reflection dependeria de campo privado.
- **Por que a gravação atômica e o `.bak`?** Porque o problema original truncou o XML com `FileMode.Create`; a gravação nova não pode repetir isso, e o `.bak` recupera a última configuração boa se a cópia antiga truncar antes do restart.
- **Por que não mudar o nome de volta?** O dono decidiu "Media Bar Plus"; o nome não é a causa, a limpeza do Jellyfin é.
- **Risco aceito:** a cópia antiga e as tarefas antigas podem rodar até o restart; o log pede o restart e o `.bak` protege a configuração.

## Revisão 1 (dois revisores independentes)

Achados aceitos:

1. O catch no getter era código morto: o `LoadConfiguration` engole o cast, cria o padrão e trunca. Trocado pelo preenchimento do campo no construtor.
2. O `GetConfiguration` com flag/`HasOtherCopy` deixava janelas e não cobria o controller genérico. Trocado pelo campo preenchido no construtor.
3. O `UpdateConfiguration` no fallback não atualizava o campo do base. Agora atualiza sempre, depois de gravar.
4. A comparação de versão de três partes podia remover a própria entrada. Normalizada para quatro partes e a própria entrada é pulada por instância/caminho.
5. `RemovePlugin` pode devolver `true` só marcando `Deleted` e pode lançar. Agora confere a lista, loga "removida" ou "marcada" e tem try/catch por entrada.
6. Gravação direta podia truncar de novo. Agora é temporário + `File.Move` + `.bak`.
7. O XML pode vir com `WebConfig` nulo. Normalizado.
8. O `RestartRequired` ficava só na entrada removida. Agora é setado na própria.
9. O teste precisa de pasta única e limpeza; o `Instance`/campo estático não pode vazar entre testes.
10. O README dizia que a configuração não é migrada; a da 3.1.0.0 é mantida (mesmo XML). Corrigido.

Não aceitos ou fora do escopo:

- Varrer e remover pastas sem `meta.json`: só logamos, porque sem Id não há como provar que a pasta é nossa.
- Detectar fork com outro Id e o mesmo DLL: não removemos outro Id (regra do dono); o nosso construtor não é afetado.
- Atualizar o `manifest.json`: fica com o dono, como pedido.

## Resultado (07/12/2026)

Implementado e medido:

- `MediaBarPlugin.cs`: construtor carrega o XML com `System.Xml.Serialization.XmlSerializer` próprio, sem o cache do Jellyfin; `GetConfiguration()` único para o plugin, o provider, o controller e as transformações; `UpdateConfiguration` grava em temporário + `File.Move`, mantém `.bak`, ignora configuração de outra cópia e só publica o objeto depois de gravar; `RemoveOlderVersions` remove só versão menor do mesmo Id, pula a própria entrada por instância/caminho, normaliza versões para quatro partes, não mexe em versão inválida, marca a antiga como `Superseded` em memória para o `ProcessAlternative` não marcar a nova, restaura o status se a remoção falhar, trata erro por entrada, marca `RestartRequired` e avisa pasta sem `meta.json`.
- `StartupService.cs`: `RemoveOlderVersions` na primeira linha do `ExecuteAsync`, antes do aviso do original e do registro das transformações.
- `TrendingService.cs`, `MediaBarController.cs` e `TransformationPatches.cs`: nenhum acesso direto a `Instance.Configuration` restante.
- `README.md`: configuração da 3.1.0.0 é mantida; só original e fork antigo não migram.

Testes e medições:

- 214 verificações C# (15 novas), 58 testes JS e 18 do pacote: todos passaram.
- 91/91 mutações pegas, incluindo comparação de versão invertida, remoção de qualquer Id, versão sem normalização, versão inválida removida, versão nova virando `Superseded`, falha de remoção tratada como sucesso, construtor sem configuração, XML truncado sem `.bak`, `UpdateConfiguration` usando o serializador do Jellyfin e startup sem remoção.
- Build do plugin 12.0.0/net10.0 com 0 avisos e 0 erros.
- Repro com as DLLs 3.1.0.0 e 3.1.1.0 em `AssemblyLoadContext` separados e o cache do `MyXmlSerializer` simulado: a segunda cópia carrega `TrendingUrl` e o XML permanece intacto.
- Revisões independentes feitas como passadas separadas; achados incorporados (campo no construtor, `.bak`, gravação atômica, normalização de versão, versão inválida, `ProcessAlternative`, `RestartRequired`, try/catch por entrada, README).

Pacote:

- `dist/MediaBarPlus-12.0.0.zip`, 106.416 bytes.
- MD5 `6b1afbc83c8e2d00cc7c4a92e30d7242`.
- SHA256 `b58cee79290befe76afdde2500a4d1fe75f796c47a49aac538786fa255d1413f`.
- `meta.json`: nome "Media Bar Plus", owner `Tavares (based on the work of MakD and IAmParadox27)`, versão 3.1.1.0, GUID `9d98372c-f86d-4053-b058-403201e4484b`, `targetAbi` 12.0.0.0; DLL 3.1.1.0/net10.0 com os quatro recursos embutidos.

Pendências e riscos:

- O dono ainda precisa repetir o teste de atualização com este zip num Jellyfin real. A publicação já foi feita (commit, tag e release abaixo).
- O `manifest.json` publicado aponta para a 3.1.1.0 com o checksum deste zip.
- Até o restart, a cópia antiga e a tarefa antiga podem rodar e re-registrar as transformações antigas; o `.bak` guarda a última configuração boa e o log pede o restart.
- Pasta antiga sem `meta.json` não é removida (não há Id para provar que é nossa); só é logada para remoção manual.
- O controller genérico do Jellyfin na cópia antiga ainda usa o código antigo; fora do nosso alcance até o restart.

Publicação:

- Commit `893eef4` em `main`, tag `v3.1.1.0`, release `https://github.com/iMund/jellyfin-plugin-media-bar/releases/tag/v3.1.1.0`.
- Asset `MediaBarPlus-12.0.0.zip` baixado da release com os mesmos 106.416 bytes, MD5 `6b1afbc83c8e2d00cc7c4a92e30d7242` e SHA256 `b58cee79290befe76afdde2500a4d1fe75f796c47a49aac538786fa255d1413f`.
- `manifest.json` publicado aponta para a 3.1.1.0 com esse checksum; a URL do asset responde 200.
