# 3.2.0.0 — Chave da API do Seerr como segredo

## Problema

Hoje a chave da API do Seerr fica em `PluginConfiguration.TrendingApiKey`, no XML do plugin. O endpoint genérico do Jellyfin (`GET /Plugins/{id}/Configuration`) devolve o objeto inteiro, então a chave volta ao navegador e a página a preenche no campo. Qualquer extensão, cache ou captura de tela do painel vê o valor.

A 3.2.0.0 tira a chave do XML e do navegador, guarda em arquivo próprio com permissão `0600` e expõe só o estado ("tem chave" / "não tem") para a página. Quem atualiza da 3.1.x não cola a chave de novo.

## Decisões

1. **Arquivo**: `data/MediaBarPlus/seerr-api-key` (o mesmo `DataPath` usado por `trending.json`). Conteúdo: a chave crua, trimada, sem JSON, sem BOM e sem quebra de linha.
2. **Estado explícito**: a leitura devolve `Absent`, `Present` ou `Unreadable`. Ausente e ilegível são coisas diferentes: a migração nunca sobrescreve um arquivo que existe mas não pode ser lido, e nunca apaga a chave do XML nesse caso.
3. **Permissão**: criar um temporário novo com `UnixCreateMode = UserRead | UserWrite` (0600), verificar o modo antes de escrever a chave e mover sobre o arquivo final. Se o volume recusar o modo Unix, tentar sem ele, gravar, aplicar/verificar 0600 e, se continuar diferente, registrar aviso **sem o valor** e continuar. Em Windows não há permissão Unix: gravar normalmente e documentar a ACL.
4. **Escrita atômica**: temporário único no mesmo diretório (`seerr-api-key.<guid>.tmp`), `FileMode.CreateNew`, `try/finally` apaga o temporário, `File.Move(temp, path, overwrite: true)`. `Clear()` apaga o arquivo final e temporários órfãos. Lock estático único para leitura, escrita e remoção (evita violação de compartilhamento no Windows).
5. **Migração na partida**: só move a chave do XML quando o store está `Absent`. Se está `Present`, a chave do arquivo é a fonte e a do XML é descartada. Se está `Unreadable`, não mexe em nada e avisa. Em memória, `TrendingApiKey` é sempre zerada. Se o `SetKey` falhar, o XML **não** é sanitizado (a chave não se perde) e a próxima partida tenta de novo.
6. **XML**: `TrendingApiKey` continua existindo (vazia) para o XML da 3.1.x ser lido. `SaveConfigurationToFile` grava um clone sem a chave e devolve esse clone; `UpdateConfiguration` guarda o clone em `Configuration`. O `.bak` é sempre sanitizado, inclusive no `CopyConfigurationBackup`, usando um helper novo `WriteConfigurationFile` (serializador próprio, temporário e move), que não migra nem toca no `.bak`.
7. **Rota genérica não grava segredo**: se um cliente antigo mandar `TrendingApiKey` no corpo de `UpdateConfiguration`, o valor é descartado (não vai para o arquivo, não fica em memória). O único caminho de escrita é a rota nova.
8. **Rotas novas** (ambas `[Authorize(Policy = Policies.RequiresElevation)]`, `Cache-Control: no-store`):
   - `GET MediaBarPlus/Secrets` → `{ "hasSeerrApiKey": true|false }`. Nunca devolve o valor.
   - `POST MediaBarPlus/Secrets` com `{ "seerrApiKey": "...", "clearSeerrApiKey": false }` → devolve o mesmo booleano. Em branco mantém; `clearSeerrApiKey: true` apaga; `clear` junto com chave real é 400; acima de 512 caracteres é 400 (512 aceita); caractere de controle é 400; corpo nulo é 400.
9. **Clear durável e fail-closed**: antes de apagar o store, a rota exige `MediaBarPlugin.Instance` e sanitiza o XML principal e o `.bak` sob o mesmo lock do save. Se a sanitização falhar (inclusive XML corrompido ou falha de escrita), responde 500 e **não** apaga o store. Só depois de o XML estar limpo chama `store.Clear()`. Se o `Clear` falhar, 500, XML limpo e store ainda com a chave; no restart o store vence e não há ressurreição de uma chave apagada. O POST de chave nova também sanitiza o XML legado depois de gravar; se a sanitização falhar, responde 500 com mensagem fixa (a chave nova já está salva), para não dizer sucesso com a chave antiga ainda no XML.
10. **Página**: o campo nasce vazio sempre. O estado vem da rota nova: com chave, "Saved. Leave blank to keep it." e o botão "Remove key"; sem chave, "Not set."; falha ao consultar, "Could not check key state.". Salvar manda a chave só se o campo tiver algo, pela rota nova; `buildConfiguration` não inclui `TrendingApiKey`. Quando o campo tem chave, o `POST Secrets` acontece **antes** do `updatePluginConfiguration`: assim uma chave nova substitui um arquivo `Unreadable` mesmo que o XML ainda tenha a chave legada. O campo só é limpo depois que a chave e a config foram salvas. Se a chave salvar e a config falhar, mostra "Key saved; settings not saved."; se a chave falhar, "Could not save the API key."; o sucesso do dashboard só aparece depois dos dois.
11. **Versão**: 3.2.0.0 no `.csproj`, `AssemblyInfo.cs`, `empacotar.sh` e no teste de metadata. Mesmo GUID, mesmo nome de DLL, mesmas rotas existentes, mesma pasta de dados. `manifest.json` não é editado; a entrada 3.2.0.0 é publicada pelo dono depois do zip.

## Desenho

### 1. `SeerrApiKeyStore` (novo)

Arquivo `src/Jellyfin.Plugin.MediaBar/Services/SeerrApiKeyStore.cs`.

```csharp
public enum SeerrApiKeyStatus
{
    Absent,
    Present,
    Unreadable,
}

public readonly record struct SeerrApiKeySnapshot(SeerrApiKeyStatus Status, string? Key)
{
    public bool HasKey => Status == SeerrApiKeyStatus.Present;
}

public interface ISeerrApiKeyStore
{
    SeerrApiKeySnapshot Read();
    void SetKey(string key);
    void Clear();
}

public sealed class SeerrApiKeyStore : ISeerrApiKeyStore
{
    public const int MaxKeyLength = 512;
    public const int MaxKeyBytes = 2048;
    public SeerrApiKeyStore(IApplicationPaths applicationPaths, ILogger<SeerrApiKeyStore> logger);
}
```

- Caminho: `Path.Combine(applicationPaths.DataPath, "MediaBarPlus", "seerr-api-key")`.
- `Read()` (sob o lock):
  - abre com `FileShare.ReadWrite | FileShare.Delete` e lê no máximo `MaxKeyBytes + 1` bytes num buffer; não usa `FileInfo.Length` antes (diretório viraria `Absent` e haveria corrida de tamanho);
  - `FileNotFoundException`/`DirectoryNotFoundException` → `Absent`;
  - `IOException`/`UnauthorizedAccessException`/diretório no lugar do arquivo → `Unreadable` (aviso fixo uma vez);
  - mais de `MaxKeyBytes` bytes → `Unreadable` (não trunca);
  - remove só o BOM UTF-8 (`EF BB BF`) e decodifica com `UTF8Encoding(false, throwOnInvalidBytes: true)`; UTF-16 ou bytes inválidos → `Unreadable`;
  - conteúdo trimado vazio → `Absent`;
  - mais de 512 caracteres ou caractere de controle interno → `Unreadable` (arquivo adulterado, aviso fixo);
  - senão `Present` com a chave.
- `SetKey(key)` (sob o lock):
  - `key.Any(char.IsControl)` **antes** do trim → `ArgumentException("The Seerr API key contains invalid characters.")`;
  - trim; vazio → `Clear()`;
  - `Length > 512` → `ArgumentException("The Seerr API key is too long.")`;
  - `Directory.CreateDirectory`;
  - limpa temporários órfãos;
  - cria `seerr-api-key.<guid>.tmp` com 0600 (regra 3), verifica o modo, escreve UTF-8 sem BOM, `Flush(true)`;
  - `File.Move(temp, path, overwrite: true)`;
  - `finally` apaga o temporário.
- `Clear()` (sob o lock): apaga o final e os `seerr-api-key.*.tmp`. Não lança se não existe; propaga erro de permissão para o controller responder 500.
- Nenhuma mensagem de log inclui a chave, o tamanho ou um pedaço. Mensagens fixas.
- Windows: nenhum `UnixCreateMode`/`SetUnixFileMode`/`GetUnixFileMode` fora de `if (!OperatingSystem.IsWindows())`.

### 2. `MediaBarPlugin`

**Construtor**: `_secrets = serviceProvider.GetService<ISeerrApiKeyStore>();`. Se for nulo, loga uma mensagem fixa e não migra nem sanitiza (o controller também responde 503). O log usa `serviceProvider.GetService<ILogger<MediaBarPlugin>>() ?? NullLogger<MediaBarPlugin>.Instance`; não criar um store paralelo ao do DI. Nos testes, o `CriarPlugin` registra o fake.

**Migração**:
```
string legacy = Configuration.TrendingApiKey?.Trim() ?? "";
Configuration.TrendingApiKey = "";
if (_secrets is not null && legacy.Length > 0)
{
    snapshot = _secrets.Read();
    if (snapshot.Status == Absent)
    {
        try { _secrets.SetKey(legacy); canSanitize = true; }
        catch { log fixo; canSanitize = false; }   // XML fica com a chave
    }
    else if (snapshot.Status == Present) canSanitize = true;
    else { log fixo; canSanitize = false; }        // Unreadable: não sobrescreve
}
else if (_secrets is not null) canSanitize = _secrets.Read().Status == Present;

if (canSanitize)
{
    try { if (_loadedFromBackup) WriteConfigurationFile(ConfigurationFilePath, Configuration); }
    catch { log fixo; }
    try { SanitizeConfigurationFile(ConfigurationFilePath); } catch { log fixo; }
    try { SanitizeConfigurationFile(ConfigurationFilePath + ".bak"); } catch { log fixo; }
}
```

- `_loadedFromBackup` é definido em `LoadConfigurationFromFile`: `true` quando o principal não carregou e o `.bak` foi usado. Nesse caso, gravar o principal com a configuração sanitizada substitui o arquivo corrompido; depois sanitizar o `.bak`.
- `SanitizeConfigurationFile(path)`: se o arquivo não existe, retorna. Se carrega e tem chave, zera e `WriteConfigurationFile`. Se não carrega, **não** sobrescreve (pode conter a chave em texto e ser recuperável); log fixo. O clear trata corrompido como falha, não como sucesso.
- Se ambos os XML estão corrompidos, o plugin abre com a configuração padrão e não toca nos arquivos; log fixo. Caso extremo documentado.
- Cada arquivo é tratado em seu próprio `try`, para uma falha no principal não impedir a sanitização do `.bak`.

**`WriteConfigurationFile(path, configuration)`** (novo helper privado): `XmlSerializer` próprio, `XmlWriterSettings` com UTF-8 sem BOM, temporário `path + ".tmp"`, `File.Move(..., overwrite: true)`, `finally` apaga o temporário. Não migra, não mexe no `.bak`, não usa o serializador cacheado do Jellyfin.

**`SaveConfigurationToFile(configuration)`** (sob `ConfigurationSaveLock`):
1. Fonte: tenta o principal; se não carrega, tenta o `.bak`; se nenhum, `source = null`.
2. Se `source` tem chave legada:
   - store `Absent` → tenta `SetKey`; se falhar, lança `InvalidOperationException` com mensagem fixa e **não grava**;
   - store `Unreadable` ou store nulo → lança a mesma exceção e não grava;
   - store `Present` → segue (a legada é descartada).
3. `sanitized = configuration.WithoutSecrets()`.
4. Grava o `.bak` a partir de `source.WithoutSecrets()` quando `source` existe; se `source` é nulo, não toca no `.bak` existente.
5. Grava o principal com `sanitized`, move e **devolve `sanitized`**.
- Se o principal está corrompido e o `.bak` é a fonte, o passo 4 grava o `.bak` sanitizado e o passo 5 substitui o principal corrompido. A chave foi migrada no passo 2.
- Se ambos estão corrompidos, grava só o principal novo; o `.bak` corrompido fica intocado (caso extremo, documentado).

**`UpdateConfiguration`**: chama `SaveConfigurationToFile(typed)`, atribui o clone devolvido a `Configuration` e dispara `ConfigurationChanged` com ele. O objeto do cliente não é retido.

**`PluginConfiguration.WithoutSecrets()`**: público; `MemberwiseClone` + `TrendingApiKey = string.Empty`. Não muta o original. O `WebConfig` é compartilhado; `GetConfiguration`/`RefreshOriginalWarning` podem escrever nele, então o clone não promete isolamento do `WebConfig` — only da chave.

**`CopyConfigurationBackup`** (chamado por `RemoveOlderVersions`, sob `ConfigurationSaveLock`):
- carrega o principal; se não carrega, não copia e avisa;
- se o principal tem chave:
  - store `Absent` → tenta `SetKey`; se falhar, **não copia** e não sanitiza, avisa;
  - store `Present` → segue;
  - store `Unreadable` ou `_secrets` nulo → **não copia** e não sanitiza, avisa;
  - depois de migrar (ou com store `Present`), sanitiza o principal com `SanitizeConfigurationFile` e copia `source.WithoutSecrets()` para o `.bak`;
- se o principal não tem chave, copia `source.WithoutSecrets()` para o `.bak` mesmo com `_secrets` nulo;
- nunca usa `File.Copy` direto.

**`DiscardLegacySeerrApiKey()`** (público, sob `ConfigurationSaveLock`):
- zera `Configuration.TrendingApiKey`;
- sanitiza o principal e o `.bak` sem migrar; se um arquivo existe e não carrega ou não pode ser escrito, retorna `false` (não apaga o store);
- captura `IOException`/`UnauthorizedAccessException` de `WriteConfigurationFile`, loga fixo e retorna `false`;
- se um arquivo carrega e tem chave, reescreve sem; se não tem, não reescreve;
- se um arquivo não existe, ok;
- retorna `true` só se os dois estão limpos ou ausentes.

### 3. Rotas no `MediaBarController`

Arquivo `Controllers/MediaBarController.cs`, depois das rotas de trending:

```csharp
[Authorize(Policy = Policies.RequiresElevation)]
[HttpGet("Secrets")]
public ActionResult<SeerrSecretsResponse> GetSecrets();

[Authorize(Policy = Policies.RequiresElevation)]
[HttpPost("Secrets")]
public ActionResult<SeerrSecretsResponse> SetSecrets([FromBody] SeerrSecretsRequest? request);
```

- Construtor ganha `ISeerrApiKeyStore? secrets = null` no fim (os testes existentes continuam compilando).
- Store ausente → 503 (GET e POST), sem tocar em nada.
- GET: `Cache-Control: no-store`; `Ok(new SeerrSecretsResponse { HasSeerrApiKey = store.Read().HasKey })`.
- POST:
  - `request` nulo → 400.
  - `ClearSeerrApiKey && !string.IsNullOrWhiteSpace(SeerrApiKey)` → 400 (ambíguo).
  - `ClearSeerrApiKey`:
    1. `MediaBarPlugin? plugin = MediaBarPlugin.Instance`; se nulo → 500, store intacto.
    2. `if (!plugin.DiscardLegacySeerrApiKey()) return 500;` (store intacto).
    3. `store.Clear()`; `IOException`/`UnauthorizedAccessException` → 500 (XML já limpo, store ainda com a chave).
    4. 200 `{ hasSeerrApiKey: false }`.
  - chave em branco → mantém; 200 com o estado atual.
  - senão `store.SetKey(request.SeerrApiKey)` (valor cru; o store valida controle antes do trim); `ArgumentException` → 400 com mensagem fixa; `IOException`/`UnauthorizedAccessException` → 500 com mensagem fixa (sem valor). Depois, se `MediaBarPlugin.Instance` não existe ou `DiscardLegacySeerrApiKey()` retorna `false`, responde 500 com mensagem fixa (a chave nova já está salva, mas o XML legado não foi sanitizado); se a sanitização dá certo, 200.
  - resposta sempre só `{ hasSeerrApiKey }`; `no-store`.
- Modelos em `Model/SeerrSecrets.cs` com `[JsonPropertyName]` para `hasSeerrApiKey`, `seerrApiKey`, `clearSeerrApiKey` e `error`.

### 4. Página (`config.html` + `slideshowpure.js`)

`config.html`, no campo da chave:

```html
<div class="mediaBarHint">Seerr &gt; Settings &gt; General &gt; API Key. Stored on the server; the bar and non-admin users never see it.</div>
<div class="mediaBarHint" data-id="trendingApiKeyState">Not set.</div>
<button id="removeTrendingApiKey" type="button" class="mediaBarButton" hidden>Remove key</button>
```

Adicionar ao CSS:

```css
#mediaBarPlusConfigurationPage [hidden] {
    display: none !important;
}
```

Sem essa regra, o `display: inline-flex` de `.mediaBarButton` vence o `hidden` do navegador e o botão aparece sempre.

`slideshowpure.js` (objeto `ConfigPage`, linha ~5411):

- `load(page)`: buscar `getPluginConfiguration` e `GET MediaBarPlus/Secrets` em paralelo; falha do segredo não derruba a página. Campo da chave sempre `""`. Aplicar `present`, `absent` ou `error`.
- `applySecretsState(page, hasKey)`: texto "Saved. Leave blank to keep it." ou "Not set."; mostra/esconde `#removeTrendingApiKey`; limpa o campo.
- `applySecretsError(page)`: texto "Could not check key state."; botão escondido; campo vazio.
- `buildConfiguration`: remove `TrendingApiKey` do objeto enviado.
- `saveSecrets(page)`: se o campo tem texto, `POST` com `{ seerrApiKey: valor, clearSeerrApiKey: false }`; exige `hasSeerrApiKey === true` na resposta; aplica o estado; **não limpa o campo**. Sem texto, não chama a rota. Falha → `Error` genérico, sem o objeto original.
- `saveConfiguration(page, { processResult })`: se o campo tem chave, chama `saveSecrets` **primeiro**; depois `updatePluginConfiguration`; limpa o campo só depois do PUT; depois `processPluginConfigurationUpdateResult`. Se a chave falhar, "Could not save the API key."; se o PUT falhar depois da chave, "Key saved; settings not saved."; se o PUT falhar sem chave, "Could not save the settings.". O sucesso só aparece depois dos dois.
- `save()`: em falha, usa a mensagem definida pelo `saveConfiguration` e `console.error` com mensagem fixa, sem o erro original.
- `testTrending`: o `saveConfiguration` já salva a chave e a config; depois chama `Refresh` como hoje.
- `removeSecrets(page)`: `POST` com `{ clearSeerrApiKey: true }`, exige `hasSeerrApiKey === false`; desabilita o botão durante a chamada; em falha, "Could not remove the key."; `finally` reabilita. `bindSave` liga o botão.
- Nenhuma mensagem de status inclui a chave.

### 5. `TrendingService`

- Construtor ganha `ISeerrApiKeyStore secrets` (obrigatório; os testes passam um fake).
- `GetCurrent` e `RefreshAsync` usam `_secrets.Read().Key ?? string.Empty` no lugar de `config.TrendingApiKey`.
- O hash `TrendingSourceHash` continua recebendo a chave; trocar a chave muda o hash e invalida o cache.
- `PluginServiceRegistrator`: registrar `ISeerrApiKeyStore` como singleton antes de `ITrendingService`.

### 6. Versão e README

- `Jellyfin.Plugin.MediaBar.csproj`: `<Version>3.2.0.0</Version>`.
- `Properties/AssemblyInfo.cs`: `AssemblyVersion("3.2.0.0")`.
- `empacotar.sh`: `PLUGIN_VERSION="3.2.0.0"`.
- `tests/plugin-checks/Program.cs:317`: esperar `3.2.0.0`.
- `README.md`: pasta `Media Bar Plus_3.2.0.0`; texto explicando que a chave da 3.1.x é migrada automaticamente e que quem vem do original/fork antigo ainda cola a chave.
- `manifest.json`: intocado; a entrada 3.2.0.0 é publicada pelo dono depois do zip.

## Arquivos alterados

| Arquivo | Mudança |
|---|---|
| `src/.../Services/SeerrApiKeyStore.cs` | novo store com estado, 0600, temporário único, validação e logs fixos |
| `src/.../Model/SeerrSecrets.cs` | request/response/erro das rotas |
| `src/.../Configuration/PluginConfiguration.cs` | `WithoutSecrets()` público |
| `src/.../MediaBarPlugin.cs` | `WriteConfigurationFile`, migração, save com fonte, `CopyConfigurationBackup`, `DiscardLegacySeerrApiKey` |
| `src/.../Controllers/MediaBarController.cs` | rotas `Secrets` e injeção do store |
| `src/.../Services/TrendingService.cs` | usa o store |
| `src/.../PluginServiceRegistrator.cs` | registra o store |
| `src/.../Configuration/config.html` | estado da chave, botão e regra `[hidden]` |
| `slideshowpure.js` | carga, estado, save, teste, remoção e erros |
| `tests/plugin-checks/Program.cs` | fakes, `DataPath`, testes C#, versão |
| `tests/config-page.test.mjs` | fake por rota, cenários novos, dois testes adaptados |
| `empacotar.sh`, `.csproj`, `AssemblyInfo.cs` | versão 3.2.0.0 |
| `README.md` | pasta e texto da migração |

## Casos de erro

| Caso | Comportamento |
|---|---|
| Arquivo do segredo ausente | `Absent`; trend "configure first" |
| Arquivo ilegível/sem permissão | `Unreadable`; aviso uma vez; sem valor no log; migração não sobrescreve |
| Arquivo > 512 caracteres/2048 bytes | `Unreadable`; aviso; não trunca |
| Arquivo com caractere de controle interno | `Unreadable`; aviso |
| Arquivo com BOM | BOM removido na leitura; chave trimada |
| UTF-16 ou bytes inválidos | `Unreadable`; aviso |
| Diretório no lugar do arquivo | `Unreadable`; aviso |
| Volume recusa 0600 | grava; aviso; sem valor no log |
| Chave > 512 | 400; nada gravado; chave antiga intacta |
| Chave com `\r`, `\n` ou outro controle | 400; nada gravado |
| POST sem corpo ou JSON `null` | 400 |
| `clear=true` + chave real | 400; nada muda |
| `clear=true` + branco | XML sanitizado primeiro; store apagado; 200 `false` |
| `clear=true` e XML corrompido | 500; store **não** apagado; nada muda |
| `clear=true` e falha do `Clear` | 500; XML limpo; store ainda com a chave |
| `clear=true` e `Instance` nulo | 500; store intacto |
| branco + `clear=false` | mantém; 200 estado atual |
| XML com chave e arquivo já com chave | mantém a do arquivo; sanitiza o XML |
| XML com chave e arquivo ilegível | não migra, não sanitiza, não expõe; aviso |
| XML com chave e `SetKey` falha | XML mantém a chave; memória sem; aviso; próxima partida tenta de novo |
| XML corrompido, `.bak` com chave | carrega o `.bak`, migra, grava principal e `.bak` sanitizados |
| XML principal e `.bak` corrompidos | não sobrescreve na partida; config padrão; aviso |
| Save com chave legada pendente e `SetKey` falha | save falha; XML mantém a chave |
| Save com principal corrompido e `.bak` com chave | usa o `.bak` como fonte; migra ou falha sem gravar |
| Cliente antigo manda chave no XML | descartada; XML e memória sem a chave |
| POST de chave nova e XML legado corrompido | 500; chave nova salva; XML intacto |
| POST de chave nova e `Instance` nulo | 500; chave nova salva; XML intacto |
| Rota de segredo chamada por usuário comum | 403 pelo pipeline do Jellyfin (policy no atributo) |
| Store indisponível no controller | 503 |
| Falha de IO no POST | 500 com mensagem fixa, sem valor |
| Falha ao sanitizar o XML no clear | 500; store intacto |
| Chave salva e config falha no save | chave salva; "Key saved; settings not saved." |
| `CopyConfigurationBackup` com store nulo e chave no XML | não copia; principal fica com a chave; aviso |

## Testes

### C# (`tests/plugin-checks/Program.cs`)

Preparação: `CriarPaths` cria `pasta/data` e preenche `FakeApplicationPaths.DataPath`; o bloco manual das linhas 287-304 passa a usar `CriarPastaDeTeste`, preenche `DataPath` e limpa no `finally`. `CriarPlugin` recebe o store e registra no `ServiceCollection` (além do `IPluginManager`). Fakes novos: `FakeSeerrApiKeyStore` (estado configurável, chave, falha em `SetKey`/`Clear`) e `RecordingLogger<T>`. O `Instance` dos testes de clear é o plugin criado no próprio bloco.

**Store**
1. Ausente → `Absent`, `Key` nulo.
2. Presente → chave trimada.
3. Arquivo vazio → `Absent`.
4. Arquivo > 512 caracteres → `Unreadable`; aviso; nada truncado.
5. Arquivo com controle interno → `Unreadable`; aviso.
6. Arquivo com bytes UTF-8 inválidos e arquivo UTF-16 → `Unreadable`; aviso; nada truncado.
7. Arquivo com BOM UTF-8 → `Present` sem o BOM.
8. Diretório no lugar do arquivo → `Unreadable`; aviso (a leitura abre primeiro, sem `FileInfo.Length`).
9. `SetKey` cria arquivo com `File.GetUnixFileMode` = `UserRead|UserWrite`.
10. `SetKey` corrige arquivo pré-existente 0644 para 0600.
11. `SetKey` com `.tmp` órfão 0644 → final 0600; temporário removido.
12. `SetKey` > 512 → `ArgumentException`; chave antiga intacta.
13. `SetKey` com controle → `ArgumentException`; chave antiga intacta.
14. `SetKey` vazio → `Clear`.
15. `Clear` apaga o final e os temporários.
16. 10 escritas/leituras concorrentes nunca deixam arquivo vazio/parcial; o valor final é um dos escritos.
17. Logger falso: migração, `SetKey`, `Read`, `Clear`, arquivo inválido e falha de leitura não produzem mensagem com a chave nem 8 caracteres dela (chave de 32 caracteres).

**Migração e XML**
18. XML principal com chave e `.bak` com chave, store `Absent` → migra; principal e `.bak` sem a chave; `GetConfiguration().TrendingApiKey` vazio; arquivo 0600.
19. XML com chave, store `Present` → mantém a do store; XML sanitizado.
20. XML com chave, store `Unreadable` → não migra, não sanitiza, não expõe; log fixo.
21. XML com chave, `SetKey` falha (fake) → XML mantém a chave; memória e GET sem; log fixo.
22. Migração idempotente: rodar de novo com XML sanitizado não apaga nem troca a chave.
23. Principal corrompido + `.bak` com chave → usa o `.bak`, migra, principal e `.bak` sem a chave.
24. Principal e `.bak` corrompidos → não sobrescreve; log fixo.
25. `SaveConfigurationToFile` com chave legada pendente e `SetKey` falha → não grava; XML mantém a chave. Com store bom → migra e grava sem.
26. Save com principal corrompido e `.bak` com chave, `SetKey` falha → lança e não sobrescreve nenhum dos dois; com store bom → migra, principal e `.bak` sem a chave.
27. `UpdateConfiguration` com chave no corpo e `TrendingUrl` sentinela → XML sem a chave; `GetConfiguration()` tem a URL sentinela **e** `TrendingApiKey` vazio; arquivo do segredo não muda.
28. `WithoutSecrets()` não muta o original e zera o clone.
29. `CopyConfigurationBackup` (via `RemoveOlderVersions`): criar o plugin **sem** XML com chave; gravar o XML 3.1.x com a chave no principal e no `.bak` **depois** do construtor; afirmar a chave no principal antes; então chamar `RemoveOlderVersions`. Com store `Absent`, o Copy migra e sanitiza principal e `.bak` (crus sem a chave); com store `Present`, sanitiza os dois; com `Unreadable` ou `_secrets` nulo, mantém a chave no principal e não copia, com aviso.
30. Serialização do `Configuration` (GET genérico) não contém a chave.
31. Home (`IndexHtml`) não contém a chave (teste existente, manter).

**Rotas**
32. GET `Present` → `{hasSeerrApiKey:true}`, só esse campo, `Cache-Control: no-store`.
33. GET `Absent`/`Unreadable` → `false`.
34. GET e POST com store nulo → 503.
35. GET e POST têm `[Authorize(Policy = Policies.RequiresElevation)]` e os templates certos.
36. POST chave nova → grava, devolve `true`, `no-store`; XML legado sanitizado quando o `Instance` existe. Com XML legado corrompido, 500, chave nova salva, XML intacto.
37. POST branco → mantém a chave, devolve `true`.
38. POST `clear=true` (corpo mínimo) e `clear=true` com chave em branco: começar com XML 3.1.x contendo a chave no principal **e** no `.bak` (asserção antes do POST); depois, XML principal e `.bak` crus sem a chave, store vazio, 200 `false`.
39. POST `clear=true` + chave real → 400; nada muda.
40. POST 512 caracteres → aceita; 513 → 400; chave antiga intacta.
41. POST com controle → 400; chave antiga intacta.
42. POST corpo nulo/JSON `null` → 400; store intocado.
43. POST falha de IO no `SetKey` → 500 com erro fixo, sem valor.
44. POST `clear` com XML corrompido → 500; store ainda com a chave; XML intacto.
45. POST `clear` com falha do `Clear` → 500; XML limpo; store ainda com a chave.
46. POST `clear` sem `Instance` → 500; store intacto (se testável sem reflexão; senão, limite declarado).

**Trending**
47. `GetCurrent`/`RefreshAsync` usam o store: chave só no store funciona; chave só na config (store vazio) devolve "configure first".
48. Hash muda quando a chave do store muda; cache é invalidado.
49. Cache (`trending.json`) não contém a chave (teste existente, manter).

**Versão**
50. Assembly = 3.2.0.0.

### JS (`tests/config-page.test.mjs`)

O fake de `ajax` passa a rotear por URL e método: `__secretCalls` para `MediaBarPlus/Secrets`, `__refreshCalls` para `Trending/Refresh`, `__hasSeerrApiKey`, `__secretsLoadFailure`, `__secretsSaveFailure`, `__secretsClearFailure`. Os testes que contam chamadas do Refresh passam a usar `__refreshCalls`.

1. Carrega com chave: campo vazio, "Saved. Leave blank to keep it.", botão visível (`getComputedStyle(...).display !== "none"`), config da home sem a chave.
2. Carrega sem chave: "Not set.", botão com `display: none` (não só o atributo `hidden`).
3. Salvar sem digitar chave: config sem `TrendingApiKey`; nenhuma chamada a `POST Secrets`.
4. Salvar digitando chave: `POST Secrets` **antes** do `updatePluginConfiguration`; config sem `TrendingApiKey`; campo limpo só depois do PUT; estado "Saved..."; botão visível.
5. Remover chave: `POST` com `clearSeerrApiKey: true`; estado "Not set."; botão escondido; campo vazio.
6. "Save and test" com campo vazio: salva config, não chama `POST Secrets`, chama `Refresh`.
7. "Save and test" com chave digitada: `POST Secrets` antes do `updatePluginConfiguration` e do `Refresh`; a chave não aparece no status.
8. Falha do segredo no save: `__processed` fica 0, `__saved.length` fica 0, mensagem "Could not save the API key.", `Refresh` não é chamado.
9. Falha do `GET Secrets`: página carrega a config, "Could not check key state.", botão escondido.
10. Falha do "Remove key": mensagem "Could not remove the key.", botão reabilitado, estado inalterado.
11. HTML não tem mais o texto que dizia que a página mostra a chave mascarada.
12. `saveSecrets` recebe `hasSeerrApiKey: false` → erro, campo mantém o texto, estado não vira "Saved".
13. `removeSecrets` recebe `hasSeerrApiKey: true` → erro, estado não vira "Not set.".
14. Chave salva e `updatePluginConfiguration` falha → mensagem "Key saved; settings not saved.", campo mantém o texto, estado "Saved...", `__processed` fica 0.

Dois testes existentes mudam por exigência do pedido, mantendo o resto das asserções:
- "carrega os campos do trending" deixa de esperar `chave-servidor` no campo e passa a esperar o campo vazio + estado "Saved...".
- "salva os campos do trending" deixa de esperar `config.TrendingApiKey` e passa a esperar a rota nova.

### Pacote

- `empacotar.sh` gera `MediaBarPlus-12.0.0.zip` com versão 3.2.0.0 no `meta.json` e no DLL.
- `tests/packaging.test.sh` continua passando; o teste de metadata do DLL espera 3.2.0.0.
- Conferir GUID, nome do DLL, targetAbi, `slideshowpure.js`/`.css` embutidos.

## Mutações obrigatórias

Cada uma deve derrubar pelo menos um teste; as camadas de sanitização não podem se mascarar (o save é o único ponto que sanitiza o XML; a memória usa o clone devolvido por ele).

1. Remover a migração → teste 18.
2. Migrar mesmo com o store `Present` → teste 19.
3. Sanitizar com o store `Unreadable` → teste 20.
4. Sanitizar após `SetKey` falhar → teste 21.
5. Não sanitizar o `.bak` na migração → teste 18 (criar os dois arquivos).
6. Não sanitizar o `.bak` em `CopyConfigurationBackup` → teste 29.
7. `SaveConfigurationToFile` não tentar migrar antes de gravar → teste 25.
8. `SaveConfigurationToFile` não usar o `.bak` como fonte quando o principal está corrompido → teste 26.
9. `WithoutSecrets` não zerar o clone → teste 27 (XML com a chave).
10. `UpdateConfiguration` não guardar o clone sanitizado → teste 27 (sentinela ausente).
11. GET devolver a chave → teste 32.
12. POST branco apagar → teste 37.
13. `clear` não apagar → teste 38.
14. Remover o limite de 512 → teste 40.
15. Aceitar caractere de controle → teste 41.
16. Criar o arquivo 0644 → teste 9/10.
17. Remover a policy de uma das rotas → teste 35.
18. `TrendingService` voltar a ler `config.TrendingApiKey` → teste 47.
19. Página enviar a chave no XML → teste JS 3/4.
20. Página preencher o campo com valor do servidor → teste JS 1.
21. Página não esconder o botão (CSS/`hidden`) → teste JS 2.
22. Página processar sucesso antes do segredo → teste JS 8.
23. Página salvar a config antes do segredo → teste JS 4/7.
24. Página não salvar a chave antes do `Refresh` → teste JS 7.
25. `GET Secrets` falhar e derrubar a página → teste JS 9.
26. Remover `Cache-Control: no-store` → teste 32.
27. Clear apagar o store antes de sanitizar o XML → teste 44.
28. `DiscardLegacySeerrApiKey` devolver `true` com XML corrompido → teste 44.
29. `Read` truncar em vez de `Unreadable` → teste 4.
30. `Read` usar UTF-8 com substituição → teste 6.
31. `saveSecrets` aceitar `hasSeerrApiKey: false` → teste JS 12.
32. `removeSecrets` aceitar `hasSeerrApiKey: true` → teste JS 13.
33. `Read` usar `FileInfo.Length` antes de abrir (diretório vira `Absent`) → teste 8.
34. `CopyConfigurationBackup` não sanitizar o principal depois de migrar → teste 29.
35. POST de chave nova devolver 200 quando `DiscardLegacySeerrApiKey` falha → teste 36.
36. `saveSecrets` limpar o campo antes do PUT → teste JS 14.
37. `saveConfiguration` usar "Could not save the settings." quando a chave falha → teste JS 8.

## Riscos e limites

- **Falha de chmod em volume real**: o código grava, verifica e avisa sem o valor; o teste cobre ext4, não um volume que ignora o modo. Limite declarado.
- **Windows**: não há 0600; o arquivo herda a ACL da pasta. Não testado nesta máquina.
- **403 real**: o teste confere a policy no atributo; o 403 é aplicado pelo pipeline do Jellyfin. A confirmação final é o teste manual no Jellyfin limpo.
- **`Instance` nulo**: o código responde 500 sem tocar no store; o teste sem reflexão privada não cobre o nulo. O `Instance` só é nulo antes de o plugin carregar; a rota não existe nesse estado. Limite declarado.
- **XML principal e `.bak` corrompidos ao mesmo tempo**: na partida não são sobrescritos (podem conter a chave em texto e ser recuperáveis); no clear, a operação falha e o store fica intacto. Caso extremo.
- **Backup do Jellyfin**: conferido no backup do Jellyfin 12: não copia `Data/MediaBarPlus`; restaurar exige recadastrar a chave.
- **Downgrade**: a 3.1.x não lê o arquivo do segredo. Voltar exige colar a chave de novo; se voltar e digitar uma chave nova no XML, a próxima 3.2.0.0 mantém a chave do arquivo (a fonte) e descarta a do XML. Para trocar, use "Remove key" e digite a nova.
- **Página antiga em cache**: uma página 3.1.x que envie a chave no XML tem o valor descartado; o teste de conexão pode usar a chave salva. Recarregar a página resolve.
- **Hash no cache**: `trending.json` guarda SHA-256 de URL + janela + páginas + chave. Não é a chave, mas é um verificador offline; risco aceito para uma chave de alta entropia.
- **Manifesto**: com a autorização de 08/12, a entrada 3.2.0.0 e o checksum (MD5 do zip) vão no commit da release; o catálogo passa a oferecer a versão depois do push.
- **Arquivo `Unreadable` na página**: a rota devolve `false`, então a página mostra "Not set." e o admin pode digitar a chave nova; o save da chave acontece antes da config e substitui o arquivo. Não há um estado separado "ilegível" no contrato público.
- **`CopyConfigurationBackup` sem store**: com `_secrets` nulo e chave no XML, o backup não é copiado e o principal fica com a chave; o startup avisa e não derruba o plugin. Com a fonte sem chave, o `.bak` é copiado sem segredo.
- **`DiscardLegacySeerrApiKey` com falha de escrita**: responde `false`, o clear devolve 500 e o store fica intacto; a chave antiga continua no XML até o admin resolver o arquivo.
- **Chave nova com XML legado corrompido**: a chave nova é salva, mas a rota responde 500 porque o XML antigo não foi sanitizado; a chave antiga pode continuar no arquivo corrompido.
- **Leitura de diretório/TOCTOU**: a leitura abre o arquivo e limita os bytes lidos, sem confiar no tamanho prévio; diretório vira `Unreadable`. Um arquivo que cresce durante a leitura é rejeitado pelo limite.
- **BOM UTF-16**: só o BOM UTF-8 é aceito; UTF-16 vira `Unreadable`, porque o contrato é uma chave UTF-8 sem BOM.
- **Config falha depois da chave salva**: a chave nova fica no store, o campo mantém o texto e a página mostra "Key saved; settings not saved."; o usuário pode salvar a config de novo.

## Critérios de aceite do dono

1. Atualizar 3.1.1.0 → 3.2.0.0 num Jellyfin limpo.
2. A chave antiga continua funcionando sem colar de novo.
3. O XML (`config.xml`) não tem mais a chave; o `.bak` também não.
4. `data/MediaBarPlus/seerr-api-key` existe com permissão `600` (Linux).
5. O painel abre com o campo vazio e "Saved. Leave blank to keep it."; "Remove key" remove; salvar sem digitar mantém.
6. O navegador não recebe a chave em nenhuma resposta (aba Network).
7. Usuário comum recebe 403 nas duas rotas `Secrets`.
8. O botão "Save and test connection" funciona com a chave salva e com uma chave digitada.

## Histórico de revisão

### Revisão 1 — encaixe no Jellyfin

Incorporado: sanitização condicionada ao sucesso da migração; XML principal corrompido reescrito a partir do `.bak`; desvio de Windows; `CopyConfigurationBackup` sanitizado; `DataPath` nos testes; sucesso só depois do segredo; temporário único e lock; migração não derruba o plugin; 0600 verificado; README; manifest com o dono.

### Revisão 1 — segurança e contrato

Incorporado: estado `Absent`/`Present`/`Unreadable`; temporário novo com 0600; leitura limitada e validação; `no-store`, 503, borda 512, `clear` + branco e corpo nulo; CSS `[hidden]`; feedback de erro; fake por rota; testes do save e do `.bak`; `DiscardLegacySeerrApiKey`; riscos.

### Revisão 2 — encaixe e segurança

Incorporado:
- `WriteConfigurationFile` declarado como helper novo (não existe no código atual);
- save usa a mesma fonte do carregamento (principal; se falhar, `.bak`) e não apaga a única chave;
- `.bak` sanitizado em todos os caminhos; corrompido no clear = falha, não sucesso;
- cada arquivo sanitizado no próprio `try`;
- clear sanitiza o XML primeiro, exige `Instance`, depois apaga o store; falha de sanitização mantém o store;
- `DiscardLegacy` e `CopyConfigurationBackup` sob `ConfigurationSaveLock`; `Unreadable` não copia;
- página salva a chave antes da config;
- sem fallback de store paralelo; `CriarPlugin` registra o fake; `WithoutSecrets` público;
- teste 27 com sentinela; teste 38 lê os XML crus; teste 44/45 com store intacto;
- UTF-8 estrito, BOM, limite de bytes, controle antes do trim;
- testes de UTF-8 inválido, diretório no lugar do arquivo, `Clear` com IO, `saveSecrets`/`removeSecrets` com contrato errado;
- mutações 27 a 32.

Não adotado, com motivo:
- **injetar abstração só para falha de chmod**: o teste de 0600 em ext4 e o aviso no código cobrem o comportamento; simular volume exótico exigiria infraestrutura desproporcional. Limite declarado.
- **HMAC no hash do cache**: o hash não é a chave e o cache é local; trocar exigiria uma chave de servidor nova e não faz parte do pedido. Risco aceito.
- **teste de `Instance` nulo sem reflexão**: o `Instance` só é nulo antes de o plugin carregar; o código responde 500 e o caso não ocorre em produção. Limite declarado.
- **logar o descarte da página antiga**: o descarte é testado; um log adicional não muda a segurança. Documentado no README.

### Revisão 3 — encaixe e segurança

Incorporado:
- `Read` abre primeiro e lê no máximo `MaxKeyBytes + 1` bytes; diretório vira `Unreadable`, sem `FileInfo.Length` antes (fecha o TOCTOU);
- BOM só UTF-8; UTF-16/bytes inválidos viram `Unreadable`;
- controller passa a chave crua para o `SetKey`, que valida controle antes do trim;
- `CopyConfigurationBackup` com `_secrets` nulo e chave no principal não copia; com migração bem-sucedida, sanitiza o principal e o `.bak`;
- `DiscardLegacySeerrApiKey` captura falha de escrita e devolve `false`; o clear e o POST de chave nova respondem 500 nesse caso (store intacto no clear; chave nova salva no POST);
- teste 38 semeia a chave no principal e no `.bak` antes do clear;
- teste 29 confere principal e `.bak`; teste 36 cobre XML corrompido no POST de chave;
- página mantém o campo até o PUT concluir, mostra "Key saved; settings not saved." e usa "Could not save the API key." quando a chave falha;
- mutações 33 a 37.

### Revisão 4 — implementação (diff, mutação e segurança)

Achados incorporados:
- **`Clear` engolia falha de exclusão.** O store usava `TryDelete`, então a rota podia responder 200 sem apagar a chave. Agora `File.Delete` propaga `IOException`/`UnauthorizedAccessException`, o controller responde 500 e a chave continua no arquivo. Teste "Clear falha quando nao consegue apagar e mantem a chave"; mutação 38.
- **`SeerrApiKeySnapshot` imprimia a chave no `ToString()` padrão** por ser `record struct`. O `ToString()` foi sobrescrito para mostrar só o estado e `HasKey`; teste "snapshot nao mostra a chave no texto".
- A mutação 20 do plano (repôr o preenchimento do campo pelo XML) é equivalente: o `clearField: true` da carga limpa o campo logo depois. A regra observável passou a ser coberta pela mutação "load não limpa o campo" e pelo cenário "limpa campo preenchido pelo navegador" (simula autofill/voltar do navegador).

Mutações executadas: 27 no C# e 16 no JS. Todas as não equivalentes derrubaram o teste esperado. A mutação 20 do plano é equivalente e está explicada acima.

### Resultado dos testes (3.2.0.0)

- C#: 282 ok, 0 falhas; build com 0 avisos.
- JS `config-page.test.mjs`: 40/40.
- JS `trending.test.mjs` + `auto-advance.test.mjs`: 31/31.
- `tests/packaging.test.sh`: 18/18.
- Mutações: 27 no C# e 16 no JS; todas as não equivalentes derrubaram o teste esperado.
- Carga: 10/10 rodadas de C# e 10/10 de JS com a CPU ocupada, sem falha e sem processo sobrando.

### Publicação (08/12/2026)

- Autorização do dono: commit, push e release da 3.2.0.0.
- Commit `5c290a8` em `main`, com código, testes, README, plano e `manifest.json` (entrada 3.2.0.0, checksum MD5 `70348b13118c17fdb6a1f0eb824f0c70`).
- Tag anotada `v3.2.0.0`; release publicada em https://github.com/iMund/jellyfin-plugin-media-bar/releases/tag/v3.2.0.0
- Asset `MediaBarPlus-12.0.0.zip`: 111.646 bytes, SHA256 `ed89fe037a10e6dd39e86064e51c605ae81ebf6b20657a952d233de5a9f7aa07`, MD5 `70348b13118c17fdb6a1f0eb824f0c70`; o digest do GitHub confere.
- Manifesto ao vivo em `main` com a entrada 3.2.0.0 e o mesmo checksum.
