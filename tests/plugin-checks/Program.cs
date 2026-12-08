using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.MediaBarPlus;
using Jellyfin.Plugin.MediaBarPlus.Configuration;
using Jellyfin.Plugin.MediaBarPlus.Controllers;
using Jellyfin.Plugin.MediaBarPlus.Helpers;
using Jellyfin.Plugin.MediaBarPlus.Model;
using Jellyfin.Plugin.MediaBarPlus.Services;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Providers;
using MediaBrowser.Model.Serialization;
using MediaBrowser.Common.Api;
using System.Xml.Serialization;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

if (args.Length == 2 && args[0] == "--metadata")
{
    using FileStream stream = File.OpenRead(args[1]);
    using var peReader = new PEReader(stream);
    MetadataReader reader = peReader.GetMetadataReader();
    AssemblyDefinition definition = reader.GetAssemblyDefinition();

    string targetFramework = "";
    foreach (CustomAttributeHandle handle in definition.GetCustomAttributes())
    {
        CustomAttribute attribute = reader.GetCustomAttribute(handle);
        if (attribute.Constructor.Kind != HandleKind.MemberReference)
        {
            continue;
        }

        MemberReference member = reader.GetMemberReference(
            (MemberReferenceHandle)attribute.Constructor);
        if (member.Parent.Kind != HandleKind.TypeReference)
        {
            continue;
        }

        TypeReference type = reader.GetTypeReference(
            (TypeReferenceHandle)member.Parent);
        if (reader.GetString(type.Name) != "TargetFrameworkAttribute")
        {
            continue;
        }

        BlobReader blob = reader.GetBlobReader(attribute.Value);
        if (blob.ReadUInt16() != 1)
        {
            continue;
        }

        targetFramework = blob.ReadSerializedString() ?? "";
        break;
    }

    Console.WriteLine($"version={definition.Version}");
    Console.WriteLine($"tfm={targetFramework}");
    return 0;
}

int failures = 0;

void Check(string name, bool condition, string detail = "")
{
    if (condition)
    {
        Console.WriteLine($"ok   {name}");
        return;
    }

    failures++;
    Console.WriteLine($"FAIL {name} {detail}");
}

const string Template = """
{{CssLink}}
<script>window.MediaBarConfig = {{WebConfigJson}};</script>
<script defer src="{{AssetBaseUrl}}/slideshowpure.js?v={{AssetVersion}}"></script>
""";

const string OriginalSvg =
    "<svg xmlns=\"http://www.w3.org/2000/svg\">{{AssetBaseUrl}}{{AssetVersion}}<path d=\"M0 0\"/></svg> $1 $& $$ </script> \"aspas\" + & '";

var config = new PluginConfiguration
{
    VersionString = "2.4.12.0",
    WebConfig = new WebConfig
    {
        ImageSvgs = new ImageSvgs
        {
            ImdbLogo = OriginalSvg,
            FreshTomato = null,
        },
        ShuffleInterval = 5000,
        EnableTrailers = false,
    },
};

const string Contents =
    "<!doctype html><html><head><title>Jellyfin</title></head><body><div id=\"root\"></div></body></html>";

string html = TransformationPatches.BuildIndexHtml(
    Contents,
    Template,
    config,
    "../MediaBarPlus",
    "3.0.4.0");

Check("injeta antes de </head>", html.IndexOf("slideshowpure.js", StringComparison.Ordinal) <
    html.IndexOf("</head>", StringComparison.Ordinal));

Check("um só </head>", Count(html, "</head>") == 1, Count(html, "</head>").ToString());
Check("um só link", Count(html, "slideshowpure.css") == 1);
Check("um só script", Count(html, "slideshowpure.js") == 1);
Check("versão na URL", html.Contains("slideshowpure.js?v=3.0.4.0", StringComparison.Ordinal));
Check("base embutida", html.Contains("../MediaBarPlus/slideshowpure.js", StringComparison.Ordinal));
Check("sem placeholders do template",
    !html.Contains("{{WebConfigJson}}", StringComparison.Ordinal) &&
    !html.Contains("{{CssLink}}", StringComparison.Ordinal) &&
    !html.Contains("{{AssetBaseUrl}}/slideshowpure", StringComparison.Ordinal) &&
    !html.Contains("?v={{AssetVersion}}", StringComparison.Ordinal));

const string Marker = "window.MediaBarConfig = ";
int start = html.IndexOf(Marker, StringComparison.Ordinal);
Check("config presente", start >= 0);
Check("config antes do script", start >= 0 &&
    html.IndexOf("slideshowpure.js", StringComparison.Ordinal) > start);
start += Marker.Length;
int end = html.IndexOf(";</script>", start, StringComparison.Ordinal);
Check("config termina", end > start);

string json = html[start..end];
Check("json sem </script>", !json.Contains("</script>", StringComparison.Ordinal));
Check("json sem <svg", !json.Contains("<svg", StringComparison.Ordinal));

using JsonDocument document = JsonDocument.Parse(json);
JsonElement svg = document.RootElement
    .GetProperty("ImageSvgs")
    .GetProperty("ImdbLogo");

Check("svg volta igual", svg.GetString() == OriginalSvg);
Check("número preservado",
    document.RootElement.GetProperty("ShuffleInterval").GetInt32() == 5000);
Check("booleano preservado",
    document.RootElement.GetProperty("EnableTrailers").GetBoolean() == false);
Check("Enabled habilitado no JSON",
    document.RootElement.GetProperty("Enabled").GetString() == "Enabled");

var disabledConfig = new PluginConfiguration
{
    Enabled = MediaBarState.Disabled,
    VersionString = "embedded",
    WebConfig = new WebConfig { ShuffleInterval = 5000 },
};

string disabledHtml = TransformationPatches.BuildIndexHtml(
    Contents,
    Template,
    disabledConfig,
    "../MediaBarPlus",
    "3.0.4.0");

Check("desabilitado ainda injeta o script",
    disabledHtml.Contains("slideshowpure.js", StringComparison.Ordinal) &&
    disabledHtml.IndexOf("slideshowpure.js", StringComparison.Ordinal) <
    disabledHtml.IndexOf("</head>", StringComparison.Ordinal));
Check("desabilitado nao injeta o css",
    !disabledHtml.Contains("slideshowpure.css", StringComparison.Ordinal));

int disabledStart = disabledHtml.IndexOf(Marker, StringComparison.Ordinal);
Check("config presente com desabilitado", disabledStart >= 0);
disabledStart += Marker.Length;
int disabledEnd = disabledHtml.IndexOf(
    ";</script>",
    disabledStart,
    StringComparison.Ordinal);
Check("config de desabilitado termina", disabledEnd > disabledStart);

using JsonDocument disabledDocument = JsonDocument.Parse(
    disabledHtml[disabledStart..disabledEnd]);
Check("Enabled desabilitado no JSON",
    disabledDocument.RootElement.GetProperty("Enabled").GetString() == "Disabled");

// --- 3.4.0.0: layout por aparelho ---

var layoutPadrao = new WebConfig();
Check("config 3.4 tem layout padrao",
    layoutPadrao.LayoutDesktop == "marquee" &&
    layoutPadrao.LayoutMobile == "marquee" &&
    layoutPadrao.AllowUserLayout,
    $"{layoutPadrao.LayoutDesktop}/{layoutPadrao.LayoutMobile}/{layoutPadrao.AllowUserLayout}");

Check("allow user layout padrao true", layoutPadrao.AllowUserLayout);

var layoutNormalizado = new WebConfig
{
    LayoutDesktop = "PLATE",
    LayoutMobile = " Classic ",
};
Check("layout desktop normaliza",
    layoutNormalizado.LayoutDesktop == "plate",
    layoutNormalizado.LayoutDesktop);
Check("layout mobile aceita classic",
    layoutNormalizado.LayoutMobile == "classic",
    layoutNormalizado.LayoutMobile);

var layoutInvalido = new WebConfig
{
    LayoutDesktop = "bogus",
    LayoutMobile = string.Empty,
};
Check("layout invalido vira marquee",
    layoutInvalido.LayoutDesktop == "marquee" &&
    layoutInvalido.LayoutMobile == "marquee",
    $"{layoutInvalido.LayoutDesktop}/{layoutInvalido.LayoutMobile}");

var layoutConfig = new PluginConfiguration
{
    TrendingApiKey = "segredo-do-layout",
    WebConfig = new WebConfig
    {
        LayoutDesktop = "plate",
        LayoutMobile = "classic",
        AllowUserLayout = false,
    },
};

string layoutHtml = TransformationPatches.BuildIndexHtml(
    Contents,
    Template,
    layoutConfig,
    "../MediaBarPlus",
    "3.4.0.0");

int layoutStart = layoutHtml.IndexOf(Marker, StringComparison.Ordinal);
Check("config de layout presente", layoutStart >= 0);
layoutStart += Marker.Length;
int layoutEnd = layoutHtml.IndexOf(
    ";</script>",
    layoutStart,
    StringComparison.Ordinal);
Check("config de layout termina", layoutEnd > layoutStart);

string layoutJson = layoutHtml[layoutStart..layoutEnd];
using JsonDocument layoutDocument = JsonDocument.Parse(layoutJson);
JsonElement layoutRoot = layoutDocument.RootElement;
Check("patch inclui os tres campos",
    layoutRoot.GetProperty("LayoutDesktop").GetString() == "plate" &&
    layoutRoot.GetProperty("LayoutMobile").GetString() == "classic" &&
    layoutRoot.GetProperty("AllowUserLayout").GetBoolean() == false);
Check("patch trava layout quando escolha desligada",
    layoutRoot.TryGetProperty("lock", out JsonElement layoutLock) &&
    layoutLock.ValueKind == JsonValueKind.Array &&
    layoutLock.EnumerateArray().Any(item => item.GetString() == "layout"));
Check("patch de layout nao vaza segredo",
    !layoutJson.Contains("segredo-do-layout", StringComparison.Ordinal) &&
    !layoutRoot.TryGetProperty("TrendingApiKey", out _));

var layoutAbertoConfig = new PluginConfiguration
{
    WebConfig = new WebConfig { AllowUserLayout = true },
};
string layoutAbertoHtml = TransformationPatches.BuildIndexHtml(
    Contents,
    Template,
    layoutAbertoConfig,
    "../MediaBarPlus",
    "3.4.0.0");
int abertoString = layoutAbertoHtml.IndexOf(Marker, StringComparison.Ordinal) + Marker.Length;
int abertoFim = layoutAbertoHtml.IndexOf(
    ";</script>",
    abertoString,
    StringComparison.Ordinal);
using JsonDocument layoutAbertoDocument = JsonDocument.Parse(
    layoutAbertoHtml[abertoString..abertoFim]);
Check("patch nao trava quando escolha ligada",
    !layoutAbertoDocument.RootElement.TryGetProperty("lock", out _));

var cdnConfig = new PluginConfiguration
{
    VersionString = "2.4.12.0",
    AllowUnpinnedRefs = false,
};

Check("12.4 ignora CDN",
    TransformationPatches.ResolveAssetBaseUrl(cdnConfig, "12.4.0") == "../MediaBarPlus");
Check("10.11 mantém CDN",
    TransformationPatches.ResolveAssetBaseUrl(cdnConfig, "10.11.9") ==
    "https://cdn.jsdelivr.net/gh/IAmParadox27/jellyfin-plugin-media-bar@2.4.12.0");

var embeddedConfig = new PluginConfiguration { VersionString = "embedded" };
Check("10.11 embutido",
    TransformationPatches.ResolveAssetBaseUrl(embeddedConfig, "10.11.9") == "../MediaBarPlus");

Check("sem </head> devolve original",
    TransformationPatches.BuildIndexHtml("<html></html>", Template, config, "../MediaBarPlus", "1") ==
    "<html></html>");

var nullVersionConfig = new PluginConfiguration { VersionString = null! };
string nullVersionResult;
try
{
    nullVersionResult = TransformationPatches.ResolveAssetBaseUrl(nullVersionConfig, "10.11.9");
}
catch (Exception ex)
{
    nullVersionResult = "EXC:" + ex.GetType().Name;
}

Check("versao nula usa embutido", nullVersionResult == "../MediaBarPlus", nullVersionResult);

var injectionVersionConfig = new PluginConfiguration
{
    VersionString = "2.4.12.0\" onload=\"alert(1)",
    AllowUnpinnedRefs = true,
};
Check("versao com aspas usa embutido",
    TransformationPatches.ResolveAssetBaseUrl(injectionVersionConfig, "10.11.9") == "../MediaBarPlus");

var branchConfig = new PluginConfiguration
{
    VersionString = "feature/foo",
    AllowUnpinnedRefs = true,
};
Check("branch segura vai para o CDN",
    TransformationPatches.ResolveAssetBaseUrl(branchConfig, "10.11.9") ==
    "https://cdn.jsdelivr.net/gh/IAmParadox27/jellyfin-plugin-media-bar@feature/foo");

string encodedHtml = TransformationPatches.BuildIndexHtml(
    Contents,
    Template,
    config,
    "../x\" onload=\"alert(1)",
    "1\" onload=\"alert(2)");
Check("base e versao escapadas no HTML",
    encodedHtml.Contains("&quot; onload=&quot;", StringComparison.Ordinal) &&
    !encodedHtml.Contains("src=\"../x\" onload=", StringComparison.Ordinal) &&
    !encodedHtml.Contains("href=\"../x\" onload=", StringComparison.Ordinal));

string etag;
_ = CallGetFile(null, out etag);
Check("etag presente", etag.StartsWith('"') && etag.EndsWith('"'), etag);
Check("etag exato responde 304", IsNotModified(CallGetFile(etag, out _)));
Check("etag em lista responde 304", IsNotModified(CallGetFile($"\"outro\", {etag}", out _)));
Check("etag com virgula dentro de aspas",
    MediaBarController.IfNoneMatchMatches("\"a,b\", \"c\"", "\"a,b\""));
Check("etag fraco responde 304", IsNotModified(CallGetFile($"W/{etag}", out _)));
Check("etag curinga responde 304", IsNotModified(CallGetFile("*", out _)));
Check("etag diferente responde 200", !IsNotModified(CallGetFile("\"outro\"", out _)));
Check("etag vazio responde 200", !IsNotModified(CallGetFile("", out _)));

Check("usuario vazio nao e aceito",
    MediaBarController.ParseUserId(Guid.Empty.ToString("D")) is null);
Guid validUserId = Guid.NewGuid();
Check("usuario valido e aceito",
    MediaBarController.ParseUserId(validUserId.ToString("D")) == validUserId);
Check("claim ausente nao e aceito",
    MediaBarController.ParseUserId(null) is null);
Check("claim invalido nao e aceito",
    MediaBarController.ParseUserId("nao-e-guid") is null);

Guid mediaBarPlusId = Guid.Parse("9d98372c-f86d-4053-b058-403201e4484b");
Guid originalMediaBarId = Guid.Parse("08f615ea-2107-4f04-89cc-091035f54448");
string pastaIdentidade = CriarPastaDeTeste("mediabar-identidade");
try
{
    (IApplicationPaths pluginPaths, FakeApplicationPaths paths) = CriarPaths(pastaIdentidade);

    IPluginManager installed = DispatchProxy.Create<IPluginManager, FakePluginManager>();
    ((FakePluginManager)(object)installed).InstalledId = originalMediaBarId;
    IPluginManager missing = DispatchProxy.Create<IPluginManager, FakePluginManager>();
    ((FakePluginManager)(object)missing).InstalledId = mediaBarPlusId;

    var services = new ServiceCollection();
    services.AddSingleton(installed);
    IXmlSerializer xmlSerializer = DispatchProxy.Create<IXmlSerializer, FakeXmlSerializer>();
    var plugin = new MediaBarPlugin(
        pluginPaths,
        xmlSerializer,
        services.BuildServiceProvider());

    Check("plugin tem o guid novo", plugin.Id == mediaBarPlusId, plugin.Id.ToString("D"));
    Check("plugin se chama media bar plus", plugin.Name == "Media Bar Plus", plugin.Name);
    Check("guid antigo fica para deteccao",
        MediaBarPlugin.OriginalMediaBarPluginId == originalMediaBarId,
        MediaBarPlugin.OriginalMediaBarPluginId.ToString("D"));

    Assembly pluginAssembly = typeof(MediaBarPlugin).Assembly;
    Check("assembly do plugin tem o nome novo",
        pluginAssembly.GetName().Name == "Jellyfin.Plugin.MediaBarPlus",
        pluginAssembly.GetName().Name ?? "");
    Check("assembly do plugin tem a versao",
        pluginAssembly.GetName().Version?.ToString() == "3.4.1.0",
        pluginAssembly.GetName().Version?.ToString() ?? "");
    Check("assembly do plugin tem o titulo novo",
        pluginAssembly.GetCustomAttribute<AssemblyTitleAttribute>()?.Title == "Media Bar Plus",
        pluginAssembly.GetCustomAttribute<AssemblyTitleAttribute>()?.Title ?? "");
    Check("assembly do plugin tem o produto novo",
        pluginAssembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product == "Media Bar Plus",
        pluginAssembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product ?? "");
    Check("assembly do plugin credita o dono",
        pluginAssembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company == "Tavares",
        pluginAssembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company ?? "");
    Check("assembly do plugin credita os autores originais",
        pluginAssembly.GetCustomAttribute<AssemblyDescriptionAttribute>()?.Description?.Contains(
            "MakD and IAmParadox27",
            StringComparison.Ordinal) == true);

    PluginPageInfo page = plugin.GetPages().Single();
    Check("pagina de configuracao usa o nome novo",
        page.Name == "Media Bar Plus",
        page.Name);
    Check("pagina de configuracao mantem o recurso",
        page.EmbeddedResourcePath == "Jellyfin.Plugin.MediaBarPlus.Configuration.config.html",
        page.EmbeddedResourcePath);

    Check("detecta o media bar original instalado",
        MediaBarPlugin.IsOriginalMediaBarInstalled(installed));
    Check("nao confunde o proprio plugin com o original",
        !MediaBarPlugin.IsOriginalMediaBarInstalled(missing));

    plugin.RefreshOriginalWarning(installed);
    Check("configuracao avisa o original instalado",
        plugin.Configuration.WebConfig.OriginalMediaBarInstalled);
    plugin.RefreshOriginalWarning(missing);
    Check("configuracao sem o original nao avisa",
        !plugin.Configuration.WebConfig.OriginalMediaBarInstalled);

    plugin.UpdateConfiguration(new PluginConfiguration());
    Check("save reaplica o aviso do original",
        plugin.Configuration.WebConfig.OriginalMediaBarInstalled);

    var serializer = new XmlSerializer(typeof(WebConfig));
    using var xml = new StringWriter();
    serializer.Serialize(xml, new WebConfig { OriginalMediaBarInstalled = true });
    Check("aviso do original nao vai para o xml",
        !xml.ToString().Contains("OriginalMediaBarInstalled", StringComparison.Ordinal));
}
finally
{
    Directory.Delete(pastaIdentidade, true);
}

MethodInfo? webConfigMethod = typeof(MediaBarController).GetMethod("GetWebConfig");
Check("WebConfig exige autenticacao",
    webConfigMethod is not null &&
    webConfigMethod.GetCustomAttributes(true).Any(a => a.GetType().Name == "AuthorizeAttribute"));
RouteAttribute? controllerRoute = typeof(MediaBarController)
    .GetCustomAttributes(true)
    .OfType<RouteAttribute>()
    .FirstOrDefault();
Check("rota propria do plugin",
    controllerRoute?.Template == "MediaBarPlus",
    controllerRoute?.Template ?? "");
Check("Avatar/List removido",
    typeof(MediaBarController).GetMethod("GetAvatarsList") is null);

// --- Em alta (Seerr + TMDb) ---

var acceptedUrls = new (string Input, string Expected)[]
{
    ("http://seerr:5055", "http://seerr:5055"),
    ("https://example.com/seerr/", "https://example.com/seerr"),
    ("http://example.com/api/v1/", "http://example.com"),
    ("http://example.com/sub/api/v1", "http://example.com/sub"),
};

foreach ((string input, string expected) in acceptedUrls)
{
    Check($"url de trending aceita {input}",
        PluginConfiguration.NormalizeTrendingBaseUrl(input) == expected,
        PluginConfiguration.NormalizeTrendingBaseUrl(input) ?? "null");
}

var rejectedUrls = new[]
{
    "ftp://example.com",
    "file:///tmp/seerr",
    "javascript:alert(1)",
    "http://user:pass@example.com",
    "http://example.com/?a=1",
    "http://example.com/#frag",
    "http://example.com/../x",
    "http://example.com/a/../b",
    "http://example.com/%2e%2e/x",
    "http://example.com/a%2Fb",
    string.Empty,
    "   ",
    "seerr:5055",
    "//example.com",
    "http://",
};

foreach (string url in rejectedUrls)
{
    Check($"url de trending recusa {url}",
        PluginConfiguration.NormalizeTrendingBaseUrl(url) is null,
        PluginConfiguration.NormalizeTrendingBaseUrl(url) ?? "null");
}

Check("janela day", PluginConfiguration.IsValidTrendingWindow("day"));
Check("janela week", PluginConfiguration.IsValidTrendingWindow("week"));
Check("janela DAY", PluginConfiguration.IsValidTrendingWindow("DAY"));
Check("janela Week", PluginConfiguration.IsValidTrendingWindow("Week"));
Check("janela recusa today", !PluginConfiguration.IsValidTrendingWindow("today"));
Check("janela recusa vazia", !PluginConfiguration.IsValidTrendingWindow(""));
Check("janela recusa nula", !PluginConfiguration.IsValidTrendingWindow(null));

Check("paginas 0 vira 1", PluginConfiguration.ClampTrendingPages(0) == 1);
Check("paginas 1", PluginConfiguration.ClampTrendingPages(1) == 1);
Check("paginas 3", PluginConfiguration.ClampTrendingPages(3) == 3);
Check("paginas 5", PluginConfiguration.ClampTrendingPages(5) == 5);
Check("paginas 6 vira 5", PluginConfiguration.ClampTrendingPages(6) == 5);
Check("paginas negativas viram 1", PluginConfiguration.ClampTrendingPages(-2) == 1);

string sourceHash = PluginConfiguration.TrendingSourceHash(
    "http://seerr:5055/",
    "DAY",
    3,
    "chave-de-teste");

Check("hash da fonte tem sha-256", sourceHash.Length == 64, sourceHash);
Check("hash da fonte normaliza url e janela",
    sourceHash == PluginConfiguration.TrendingSourceHash(
        "http://seerr:5055/api/v1",
        "day",
        3,
        "chave-de-teste"));
Check("hash muda com a chave",
    sourceHash != PluginConfiguration.TrendingSourceHash(
        "http://seerr:5055",
        "day",
        3,
        "outra-chave"));
Check("hash muda com a janela",
    sourceHash != PluginConfiguration.TrendingSourceHash(
        "http://seerr:5055",
        "week",
        3,
        "chave-de-teste"));
Check("hash muda com as paginas",
    sourceHash != PluginConfiguration.TrendingSourceHash(
        "http://seerr:5055",
        "day",
        4,
        "chave-de-teste"));
Check("hash normaliza paginas fora da faixa",
    PluginConfiguration.TrendingSourceHash(
        "http://seerr:5055",
        "day",
        9,
        "chave-de-teste") ==
    PluginConfiguration.TrendingSourceHash(
        "http://seerr:5055",
        "day",
        5,
        "chave-de-teste"));
Check("hash da fonte ignora espacos na chave",
    PluginConfiguration.TrendingSourceHash(
        "http://seerr:5055",
        "day",
        3,
        " chave-de-teste ") ==
    PluginConfiguration.TrendingSourceHash(
        "http://seerr:5055",
        "day",
        3,
        "chave-de-teste"));

Check("url do trending",
    TrendingUrlBuilder.Build("http://seerr:5055", 2, "week") ==
    "http://seerr:5055/api/v1/discover/trending?page=2&mediaType=all&timeWindow=week");
Check("url do trending com subpasta",
    TrendingUrlBuilder.Build("http://example.com/seerr", 1, "day") ==
    "http://example.com/seerr/api/v1/discover/trending?page=1&mediaType=all&timeWindow=day");
Check("url do trending sem a chave",
    !TrendingUrlBuilder.Build("http://seerr:5055", 1, "day")
        .Contains("chave", StringComparison.OrdinalIgnoreCase));

const string SeerrJson = """
{
  "page": 1,
  "totalPages": 3,
  "results": [
    { "id": 11, "mediaType": "movie" },
    { "id": 22, "mediaType": "tv" },
    { "id": 33, "mediaType": "person" },
    { "id": 44, "mediaType": "collection" },
    { "id": 11, "mediaType": "movie" },
    { "id": 0, "mediaType": "movie" },
    { "id": "55", "mediaType": "movie" },
    { "id": 66, "mediaType": "Movie" }
  ]
}
""";

SeerrTrendingParseResult parsed = SeerrTrendingParser.Parse(SeerrJson);
Check("parser sem erro", parsed.Error is null, parsed.Error ?? "null");
Check("parser so movie e tv", parsed.Candidates.Count == 3,
    parsed.Candidates.Count.ToString());
Check("parser mantem a ordem",
    parsed.Candidates[0].TmdbId == 11 &&
    parsed.Candidates[1].TmdbId == 22 &&
    parsed.Candidates[2].TmdbId == 66);
Check("parser normaliza o tipo",
    parsed.Candidates.All(candidate => candidate.MediaType is "movie" or "tv"));
Check("parser remove duplicata de movie 11",
    parsed.Candidates.Count(candidate => candidate.TmdbId == 11) == 1);

Check("parser recusa json invalido", SeerrTrendingParser.Parse("{").Error is not null);
Check("parser recusa html", SeerrTrendingParser.Parse("<html>login</html>").Error is not null);
Check("parser recusa corpo vazio", SeerrTrendingParser.Parse("").Error is not null);
Check("parser recusa results ausente", SeerrTrendingParser.Parse("{}").Error is not null);
Check("parser recusa results nulo",
    SeerrTrendingParser.Parse("""{"results":null}""").Error is not null);
Check("parser aceita lista vazia",
    SeerrTrendingParser.Parse("""{"results":[]}""") is { Error: null, Candidates.Count: 0 });

string manyResultsJson = "{\"results\":[" +
    string.Join(",", Enumerable.Range(1, 250)
        .Select(i => $"{{\"id\":{i},\"mediaType\":\"movie\"}}")) +
    "]}";
Check("parser corta em 200 candidatos",
    SeerrTrendingParser.Parse(manyResultsJson).Candidates.Count == 200,
    SeerrTrendingParser.Parse(manyResultsJson).Candidates.Count.ToString());
Check("parser recusa corpo gigante",
    SeerrTrendingParser.Parse(new string('x', 2 * 1024 * 1024 + 1)).Error ==
        "response too large");

var seerrHandler = new SequenceHttpMessageHandler(
    new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(
            """{"page":1,"totalPages":2,"results":[{"id":1,"mediaType":"movie"},{"id":2,"mediaType":"person"}]}""",
            Encoding.UTF8,
            "application/json"),
    },
    new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(
            """{"page":2,"totalPages":2,"results":[{"id":3,"mediaType":"tv"}]}""",
            Encoding.UTF8,
            "application/json"),
    });

var seerrClient = new SeerrClient(
    new FakeHttpClientFactory(seerrHandler),
    NullLogger<SeerrClient>.Instance);

SeerrTrendingFetchResult fetched = await seerrClient.FetchTrendingAsync(
    "http://seerr:5055",
    "chave-secreta",
    "day",
    2,
    CancellationToken.None);

Check("cliente sem erro", fetched.Error is null, fetched.Error ?? "null");
Check("cliente junta as paginas",
    fetched.Candidates.Count == 2 &&
    fetched.Candidates[0].TmdbId == 1 &&
    fetched.Candidates[1].TmdbId == 3);
Check("cliente pede duas paginas", seerrHandler.Requests.Count == 2,
    seerrHandler.Requests.Count.ToString());
Check("cliente manda a chave no cabecalho",
    seerrHandler.Requests.All(request => request.ApiKey == "chave-secreta"));
Check("cliente nao poe a chave na url",
    seerrHandler.Requests.All(request =>
        !request.Uri.Contains("chave-secreta", StringComparison.Ordinal)));
Check("cliente pede timeWindow",
    seerrHandler.Requests.All(request =>
        request.Uri.Contains("timeWindow=day", StringComparison.Ordinal)));

var missingKeyHandler = new SequenceHttpMessageHandler();
var missingKeyClient = new SeerrClient(
    new FakeHttpClientFactory(missingKeyHandler),
    NullLogger<SeerrClient>.Instance);
SeerrTrendingFetchResult missingKey = await missingKeyClient.FetchTrendingAsync(
    "http://seerr:5055", "  ", "day", 1, CancellationToken.None);
Check("cliente recusa chave vazia",
    missingKey.Error == "missing API key" && missingKeyHandler.Requests.Count == 0,
    missingKey.Error ?? "null");

var controlKeyHandler = new SequenceHttpMessageHandler();
var controlKeyClient = new SeerrClient(
    new FakeHttpClientFactory(controlKeyHandler),
    NullLogger<SeerrClient>.Instance);
SeerrTrendingFetchResult controlKey = await controlKeyClient.FetchTrendingAsync(
    "http://seerr:5055", "chave\r\nX-Teste: 1", "day", 1, CancellationToken.None);
Check("cliente recusa chave com controle",
    controlKey.Error == "invalid API key" && controlKeyHandler.Requests.Count == 0,
    controlKey.Error ?? "null");
Check("cliente pede a pagina 2",
    seerrHandler.Requests[1].Uri.Contains("page=2", StringComparison.Ordinal));

var unauthorizedHandler = new SequenceHttpMessageHandler(
    new HttpResponseMessage(HttpStatusCode.Unauthorized));
var unauthorizedClient = new SeerrClient(
    new FakeHttpClientFactory(unauthorizedHandler),
    NullLogger<SeerrClient>.Instance);
SeerrTrendingFetchResult unauthorized = await unauthorizedClient.FetchTrendingAsync(
    "http://seerr:5055", "chave", "day", 1, CancellationToken.None);
Check("cliente devolve HTTP 401", unauthorized.Error == "HTTP 401", unauthorized.Error ?? "null");
Check("cliente 401 sem itens", unauthorized.Candidates.Count == 0);

var serverErrorHandler = new SequenceHttpMessageHandler(
    new HttpResponseMessage(HttpStatusCode.InternalServerError));
var serverErrorClient = new SeerrClient(
    new FakeHttpClientFactory(serverErrorHandler),
    NullLogger<SeerrClient>.Instance);
SeerrTrendingFetchResult serverError = await serverErrorClient.FetchTrendingAsync(
    "http://seerr:5055", "chave", "day", 1, CancellationToken.None);
Check("cliente devolve HTTP 500", serverError.Error == "HTTP 500", serverError.Error ?? "null");

var htmlHandler = new SequenceHttpMessageHandler(
    new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent("<html>login</html>", Encoding.UTF8, "text/html"),
    });
var htmlClient = new SeerrClient(
    new FakeHttpClientFactory(htmlHandler),
    NullLogger<SeerrClient>.Instance);
SeerrTrendingFetchResult htmlResult = await htmlClient.FetchTrendingAsync(
    "http://seerr:5055", "chave", "day", 1, CancellationToken.None);
Check("cliente recusa html", htmlResult.Error == "not JSON", htmlResult.Error ?? "null");

var hugeHandler = new SequenceHttpMessageHandler(
    new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new OversizedHttpContent(2 * 1024 * 1024 + 1),
    });
var hugeClient = new SeerrClient(
    new FakeHttpClientFactory(hugeHandler),
    NullLogger<SeerrClient>.Instance);
SeerrTrendingFetchResult huge = await hugeClient.FetchTrendingAsync(
    "http://seerr:5055", "chave", "day", 1, CancellationToken.None);
Check("cliente recusa resposta gigante",
    huge.Error == "response too large",
    huge.Error ?? "null");

var streamingContent = new StreamingOversizedHttpContent(4 * 1024 * 1024);
var chunkedHandler = new SequenceHttpMessageHandler(
    new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = streamingContent,
    });
var chunkedClient = new SeerrClient(
    new FakeHttpClientFactory(chunkedHandler),
    NullLogger<SeerrClient>.Instance);
SeerrTrendingFetchResult chunked = await chunkedClient.FetchTrendingAsync(
    "http://seerr:5055", "chave", "day", 1, CancellationToken.None);
Check("cliente corta resposta sem content-length",
    chunked.Error == "response too large",
    chunked.Error ?? "null");
Check("cliente para de ler no teto",
    streamingContent.Remaining >= 1024 * 1024,
    streamingContent.Remaining.ToString(CultureInfo.InvariantCulture));

var partialHandler = new SequenceHttpMessageHandler(
    new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(
            """{"page":1,"totalPages":2,"results":[{"id":7,"mediaType":"movie"}]}""",
            Encoding.UTF8,
            "application/json"),
    },
    new HttpResponseMessage(HttpStatusCode.InternalServerError));
var partialClient = new SeerrClient(
    new FakeHttpClientFactory(partialHandler),
    NullLogger<SeerrClient>.Instance);
SeerrTrendingFetchResult partial = await partialClient.FetchTrendingAsync(
    "http://seerr:5055", "chave", "day", 2, CancellationToken.None);
Check("cliente usa a pagina 1 quando a 2 falha",
    partial.Error is null && partial.Candidates.Count == 1,
    partial.Error ?? "null");

var singlePageHandler = new SequenceHttpMessageHandler(
    new HttpResponseMessage(HttpStatusCode.OK)
    {
        Content = new StringContent(
            """{"page":1,"totalPages":1,"results":[{"id":8,"mediaType":"tv"}]}""",
            Encoding.UTF8,
            "application/json"),
    });
var singlePageClient = new SeerrClient(
    new FakeHttpClientFactory(singlePageHandler),
    NullLogger<SeerrClient>.Instance);
await singlePageClient.FetchTrendingAsync(
    "http://seerr:5055", "chave", "day", 3, CancellationToken.None);
Check("cliente para no totalPages", singlePageHandler.Requests.Count == 1,
    singlePageHandler.Requests.Count.ToString());

using var cancelSource = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
var cancelClient = new SeerrClient(
    new FakeHttpClientFactory(new HangingHttpMessageHandler()),
    NullLogger<SeerrClient>.Instance);
SeerrTrendingFetchResult canceled = await cancelClient.FetchTrendingAsync(
    "http://seerr:5055", "chave", "day", 1, cancelSource.Token);
Check("cliente trata cancelamento", canceled.Error == "canceled", canceled.Error ?? "null");

var matcherLookup = new FakeLookup();
matcherLookup.FoundByTmdb["movie:1"] = "guid-a";
matcherLookup.FoundByTmdb["tv:2"] = "guid-b";
matcherLookup.FoundByTmdb["movie:3"] = "guid-a";
matcherLookup.FoundByTmdb["movie:4"] = "guid-c";

var matcherCandidates = new[]
{
    new TrendingCandidate { MediaType = "movie", TmdbId = 1 },
    new TrendingCandidate { MediaType = "tv", TmdbId = 2 },
    new TrendingCandidate { MediaType = "movie", TmdbId = 3 },
    new TrendingCandidate { MediaType = "movie", TmdbId = 4 },
    new TrendingCandidate { MediaType = "movie", TmdbId = 5 },
};

IReadOnlyList<TrendingItem> matched = TrendingMatcher.Match(
    matcherCandidates,
    matcherLookup,
    2);
Check("matcher mantem a ordem e corta no limite",
    matched.Select(item => item.ItemId).SequenceEqual(new[] { "guid-a", "guid-b" }),
    string.Join(",", matched.Select(item => item.ItemId)));

IReadOnlyList<TrendingItem> matchedAll = TrendingMatcher.Match(
    matcherCandidates,
    matcherLookup,
    0);
Check("matcher pula ausente e deduplica guid",
    matchedAll.Select(item => item.ItemId).SequenceEqual(new[] { "guid-a", "guid-b", "guid-c" }),
    string.Join(",", matchedAll.Select(item => item.ItemId)));

var cacheNow = DateTimeOffset.UtcNow;
Check("cache fresco com 1h",
    TrendingCachePolicy.IsFresh(cacheNow.AddHours(-1), cacheNow));
Check("cache nao fresco com 3h",
    !TrendingCachePolicy.IsFresh(cacheNow.AddHours(-3), cacheNow));
Check("cache usavel com 6h",
    TrendingCachePolicy.IsUsable(cacheNow.AddHours(-6), cacheNow, "hash", "hash"));
Check("cache expirado com 25h",
    !TrendingCachePolicy.IsUsable(cacheNow.AddHours(-25), cacheNow, "hash", "hash"));
Check("cache de outra fonte nao serve",
    !TrendingCachePolicy.IsUsable(cacheNow.AddHours(-1), cacheNow, "hash-antigo", "hash"));
Check("cache sem hash nao serve",
    !TrendingCachePolicy.IsUsable(cacheNow.AddHours(-1), cacheNow, "", "hash"));

string responseJson = JsonSerializer.Serialize(new TrendingResponse
{
    Enabled = true,
    UpdatedAt = cacheNow,
    Items = new[] { "guid-a" },
});
Check("resposta do trending sem url ou chave",
    !responseJson.Contains("Url", StringComparison.Ordinal) &&
    !responseJson.Contains("ApiKey", StringComparison.OrdinalIgnoreCase) &&
    !responseJson.Contains("chave-de-teste", StringComparison.Ordinal));

string cacheJson = JsonSerializer.Serialize(new TrendingCache
{
    SourceHash = sourceHash,
    UpdatedAt = cacheNow,
    Items = new List<TrendingItem>
    {
        new() { MediaType = "movie", TmdbId = 1, ItemId = "guid-a" },
    },
});
Check("cache sem url, chave ou corpo",
    !cacheJson.Contains("http://", StringComparison.Ordinal) &&
    !cacheJson.Contains("chave-de-teste", StringComparison.Ordinal));

{
    IApplicationPaths cachePaths = DispatchProxy.Create<IApplicationPaths, FakeApplicationPaths>();
    var cacheFake = (FakeApplicationPaths)(object)cachePaths;
    cacheFake.DataPath = Path.Combine(
        Path.GetTempPath(),
        "mediabar-plus-cache-test-" + Guid.NewGuid().ToString("N"));
    try
    {
        var store = new FileTrendingCacheStore(cachePaths);
        store.Save(new TrendingCache
        {
            SourceHash = "hash",
            UpdatedAt = cacheNow,
            Items = new List<TrendingItem>
            {
                new() { MediaType = "movie", TmdbId = 1, ItemId = "guid-a" },
            },
        });

        string expectedCache = Path.Combine(cacheFake.DataPath, "MediaBarPlus", "trending.json");
        Check("cache do em alta fica na pasta do plugin",
            File.Exists(expectedCache),
            expectedCache);
        Check("cache do em alta nao usa a pasta antiga",
            !File.Exists(Path.Combine(cacheFake.DataPath, "MediaBar", "trending.json")));

        TrendingCache? loadedCache = store.Load();
        Check("cache do em alta carrega de volta",
            loadedCache?.SourceHash == "hash" &&
            loadedCache.Items.Count == 1 &&
            loadedCache.Items[0].ItemId == "guid-a");
    }
    finally
    {
        if (Directory.Exists(cacheFake.DataPath))
        {
            Directory.Delete(cacheFake.DataPath, true);
        }
    }
}

var homeConfig = new PluginConfiguration
{
    TrendingEnabled = true,
    TrendingUrl = "http://seerr:5055",
    TrendingApiKey = "chave-de-teste",
};
string homeWithTrending = TransformationPatches.BuildIndexHtml(
    Contents,
    Template,
    homeConfig,
    "../MediaBarPlus",
    "3.1.1.0");
Check("chave do seerr nao vai para a home",
    !homeWithTrending.Contains("chave-de-teste", StringComparison.Ordinal) &&
    !homeWithTrending.Contains("TrendingApiKey", StringComparison.Ordinal));

MethodInfo? getTrendingMethod = typeof(MediaBarController).GetMethod("GetTrending");
Check("Trending exige autenticacao",
    getTrendingMethod?.GetCustomAttributes(true).Any(
        attribute => attribute is AuthorizeAttribute) == true);
Check("rota do Trending",
    getTrendingMethod?.GetCustomAttributes(true).OfType<HttpGetAttribute>()
        .Any(attribute => attribute.Template == "Trending") == true);

MethodInfo? refreshTrendingMethod = typeof(MediaBarController).GetMethod("RefreshTrending");
AuthorizeAttribute? refreshAuthorize = refreshTrendingMethod?
    .GetCustomAttributes(true)
    .OfType<AuthorizeAttribute>()
    .FirstOrDefault();
Check("Refresh exige administrador",
    refreshAuthorize?.Policy == Policies.RequiresElevation,
    refreshAuthorize?.Policy ?? "sem policy");
Check("rota do Refresh",
    refreshTrendingMethod?.GetCustomAttributes(true).OfType<HttpPostAttribute>()
        .Any(attribute => attribute.Template == "Trending/Refresh") == true);

var fakeControllerService = new FakeTrendingControllerService();
var trendingController = new MediaBarController(fakeControllerService);
Guid trendingUserId = Guid.NewGuid();
var trendingContext = new DefaultHttpContext();
trendingContext.User = new ClaimsPrincipal(new ClaimsIdentity(
    new[] { new Claim("Jellyfin-UserId", trendingUserId.ToString()) },
    "test"));
trendingController.ControllerContext = new ControllerContext
{
    HttpContext = trendingContext,
};
ActionResult<TrendingResponse> trendingActionResult = trendingController.GetTrending();
Check("Trending usa o usuario do token",
    fakeControllerService.LastUserId == trendingUserId,
    fakeControllerService.LastUserId?.ToString() ?? "sem usuario");
Check("Trending devolve ok", trendingActionResult.Result is OkObjectResult);

var anonymousTrendingController = new MediaBarController(fakeControllerService)
{
    ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
};
Check("Trending sem usuario devolve 401",
    anonymousTrendingController.GetTrending().Result is UnauthorizedResult);

int redirectPort = GetFreePort();
using var redirectListener = new HttpListener();
redirectListener.Prefixes.Add($"http://127.0.0.1:{redirectPort}/");
redirectListener.Start();
bool redirectTargetHit = false;
Task redirectListenerTask = Task.Run(async () =>
{
    while (redirectListener.IsListening)
    {
        HttpListenerContext listenerContext;
        try
        {
            listenerContext = await redirectListener.GetContextAsync();
        }
        catch (HttpListenerException)
        {
            break;
        }
        catch (ObjectDisposedException)
        {
            break;
        }

        if (listenerContext.Request.Url?.AbsolutePath == "/target")
        {
            redirectTargetHit = true;
            listenerContext.Response.StatusCode = 200;
        }
        else
        {
            listenerContext.Response.StatusCode = 302;
            listenerContext.Response.RedirectLocation = "/target";
        }

        listenerContext.Response.Close();
    }
});

var redirectServices = new ServiceCollection();
PluginServiceRegistrator.ConfigureSeerrClient(redirectServices);
using var redirectProvider = redirectServices.BuildServiceProvider();
var redirectFactory = redirectProvider.GetRequiredService<IHttpClientFactory>();
using var redirectClient = redirectFactory.CreateClient("MediaBarSeerr");
using var redirectTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
HttpResponseMessage redirectResponse;
try
{
    redirectResponse = await redirectClient.GetAsync(
        $"http://127.0.0.1:{redirectPort}/start",
        redirectTimeout.Token);
}
catch (OperationCanceledException)
{
    redirectResponse = new HttpResponseMessage(HttpStatusCode.RequestTimeout);
}

redirectListener.Stop();
await Task.WhenAny(redirectListenerTask, Task.Delay(1000));
Check("cliente do seerr nao segue redirecionamento",
    redirectResponse.StatusCode == HttpStatusCode.Found,
    ((int)redirectResponse.StatusCode).ToString());
Check("redirecionamento nao chegou ao destino", !redirectTargetHit);

IReadOnlyList<TaskTriggerInfo> triggers =
    new TrendingRefreshTask(null!).GetDefaultTriggers().ToList();
Check("tarefa tem dois gatilhos", triggers.Count == 2, triggers.Count.ToString());
Check("tarefa roda na inicializacao",
    triggers.Any(trigger => trigger.Type == TaskTriggerInfoType.StartupTrigger));
TaskTriggerInfo? intervalTrigger = triggers
    .FirstOrDefault(trigger => trigger.Type == TaskTriggerInfoType.IntervalTrigger);
Check("tarefa roda a cada 3 horas",
    intervalTrigger?.IntervalTicks == TimeSpan.FromHours(3).Ticks,
    intervalTrigger?.IntervalTicks?.ToString() ?? "sem intervalo");

var taskService = new FakeTrendingControllerService();
await new TrendingRefreshTask(taskService).ExecuteAsync(null!, CancellationToken.None);
Check("tarefa nao forca a atualizacao", taskService.LastForce == false,
    taskService.LastForce?.ToString() ?? "sem chamada");

var serviceConfig = new PluginConfiguration
{
    TrendingEnabled = true,
    TrendingUrl = "http://seerr:5055",
    TrendingWindow = "day",
    TrendingPages = 3,
};
var serviceSecrets = new FakeSeerrApiKeyStore("chave-de-teste");
var serviceProvider = new FixedConfigurationProvider(serviceConfig);
Guid testUserId = Guid.NewGuid();
string serviceHash = PluginConfiguration.TrendingSourceHash(
    serviceConfig.TrendingUrl,
    serviceConfig.TrendingWindow,
    serviceConfig.TrendingPages,
    serviceSecrets.Key!);

var serviceCache = new TrendingCache
{
    SourceHash = serviceHash,
    UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1),
    Items = new List<TrendingItem>
    {
        new() { MediaType = "movie", TmdbId = 1, ItemId = "guid-a" },
        new() { MediaType = "tv", TmdbId = 2, ItemId = "guid-b" },
    },
};
var serviceStore = new MemoryTrendingCacheStore(serviceCache);
var serviceLookup = new FakeLookup();
serviceLookup.ValidItemIds.Add("guid-a");
serviceLookup.ValidItemIds.Add("guid-b");
var serviceSeerr = new FakeSeerrClient();
var service = new TrendingService(
    serviceProvider,
    serviceSeerr,
    serviceLookup,
    serviceStore,
    serviceSecrets,
    NullLogger<TrendingService>.Instance);

TrendingResponse current = service.GetCurrent(testUserId);
Check("leitura devolve a ordem do cache",
    current.Enabled &&
    current.Items.SequenceEqual(new[] { "guid-a", "guid-b" }),
    string.Join(",", current.Items));
Check("leitura nao chama o seerr", serviceSeerr.Calls == 0);

Guid restrictedUserId = Guid.NewGuid();
serviceLookup.HiddenItemIds[restrictedUserId] = new HashSet<string> { "guid-b" };
current = service.GetCurrent(restrictedUserId);
Check("leitura esconde o item que o usuario nao pode ver",
    current.Enabled && current.Items.SequenceEqual(new[] { "guid-a" }),
    string.Join(",", current.Items));
Check("cache global mantem o item oculto",
    serviceStore.Cache?.Items.Count == 2,
    serviceStore.Cache?.Items.Count.ToString() ?? "sem cache");
Check("lookup recebeu o usuario",
    serviceLookup.ResolveCalls.Contains(restrictedUserId));
current = service.GetCurrent(testUserId);
Check("outro usuario ve os dois itens",
    current.Items.SequenceEqual(new[] { "guid-a", "guid-b" }),
    string.Join(",", current.Items));

serviceLookup.HiddenItemIds[restrictedUserId].Add("guid-a");
Check("usuario sem itens visiveis recebe lista vazia",
    service.GetCurrent(restrictedUserId) is { Enabled: true, Items.Count: 0 });
serviceLookup.HiddenItemIds.Remove(restrictedUserId);

serviceCache.UpdatedAt = DateTimeOffset.UtcNow.AddHours(-25);
Check("cache expirado nao aparece",
    service.GetCurrent(testUserId) is { Enabled: true, Items.Count: 0 });

serviceCache.UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1);
serviceCache.SourceHash = "outra-fonte";
Check("cache de outra fonte nao aparece",
    service.GetCurrent(testUserId) is { Enabled: true, Items.Count: 0 });
serviceCache.SourceHash = serviceHash;

serviceConfig.TrendingEnabled = false;
Check("em alta desligado devolve enabled false",
    service.GetCurrent(testUserId) is { Enabled: false });
serviceConfig.TrendingEnabled = true;

serviceLookup.ValidItemIds.Clear();
serviceLookup.ValidItemIds.Add("guid-b");
serviceLookup.RenamedItemIds["guid-a"] = "guid-novo";
current = service.GetCurrent(testUserId);
Check("guid removido e rebuscado",
    current.Items.SequenceEqual(new[] { "guid-novo", "guid-b" }),
    string.Join(",", current.Items));

serviceLookup.RenamedItemIds.Clear();
serviceLookup.ValidItemIds.Clear();
serviceLookup.ValidItemIds.Add("guid-a");
serviceCache = new TrendingCache
{
    SourceHash = serviceHash,
    UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1),
    Items = new List<TrendingItem>
    {
        new() { MediaType = "movie", TmdbId = 1, ItemId = "guid-a" },
        new() { MediaType = "tv", TmdbId = 2, ItemId = "guid-b" },
    },
};
serviceStore.Cache = serviceCache;
service = new TrendingService(
    serviceProvider,
    serviceSeerr,
    serviceLookup,
    serviceStore,
    serviceSecrets,
    NullLogger<TrendingService>.Instance);
current = service.GetCurrent(testUserId);
Check("item removido e descartado",
    current.Items.SequenceEqual(new[] { "guid-a" }),
    string.Join(",", current.Items));

serviceLookup.ValidItemIds.Clear();
serviceLookup.ValidItemIds.Add("guid-a");
serviceLookup.ValidItemIds.Add("guid-b");
serviceLookup.RenamedItemIds.Clear();
serviceStore.Cache = new TrendingCache
{
    SourceHash = serviceHash,
    UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1),
    Items = new List<TrendingItem>
    {
        new() { MediaType = "movie", TmdbId = 1, ItemId = "guid-a" },
        new() { MediaType = "tv", TmdbId = 2, ItemId = "guid-b" },
    },
};
service = new TrendingService(
    serviceProvider,
    serviceSeerr,
    serviceLookup,
    serviceStore,
    serviceSecrets,
    NullLogger<TrendingService>.Instance);
serviceLookup.HiddenItemIds[restrictedUserId] = new HashSet<string> { "guid-b" };
serviceLookup.ValidItemIds.Remove("guid-a");

current = service.GetCurrent(restrictedUserId);
Check("usuario restrito perde o removido e mantem o oculto fora da resposta",
    current.Enabled && current.Items.Count == 0,
    string.Join(",", current.Items));
Check("cache mantem o item oculto quando outro sai",
    serviceStore.Cache?.Items.Select(item => item.ItemId)
        .SequenceEqual(new[] { "guid-b" }) == true,
    string.Join(",", serviceStore.Cache?.Items.Select(item => item.ItemId) ?? Array.Empty<string>()));
current = service.GetCurrent(testUserId);
Check("outro usuario continua vendo o item oculto",
    current.Items.SequenceEqual(new[] { "guid-b" }),
    string.Join(",", current.Items));
serviceLookup.HiddenItemIds.Remove(restrictedUserId);

var bigItems = Enumerable.Range(1, 150)
    .Select(i => new TrendingItem
    {
        MediaType = "movie",
        TmdbId = i,
        ItemId = $"guid-{i:D3}",
    })
    .ToList();

foreach (TrendingItem bigItem in bigItems)
{
    serviceLookup.ValidItemIds.Add(bigItem.ItemId);
}

serviceStore.Cache = new TrendingCache
{
    SourceHash = serviceHash,
    UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1),
    Items = bigItems,
};
service = new TrendingService(
    serviceProvider,
    serviceSeerr,
    serviceLookup,
    serviceStore,
    serviceSecrets,
    NullLogger<TrendingService>.Instance);
current = service.GetCurrent(testUserId);
Check("leitura corta a resposta em 100",
    current.Items.Count == 100,
    current.Items.Count.ToString());

serviceConfig.TrendingUrl = string.Empty;
TrendingRefreshResult notConfigured = await service.RefreshAsync(
    true,
    CancellationToken.None);
Check("refresh sem url nao esta configurado",
    !notConfigured.Configured && !notConfigured.Reachable);
Check("refresh sem url nao chama o seerr", serviceSeerr.Calls == 0);

serviceConfig.TrendingUrl = "http://seerr:5055";
serviceSeerr.Result = new SeerrTrendingFetchResult
{
    Candidates = new[]
    {
        new TrendingCandidate { MediaType = "movie", TmdbId = 10 },
        new TrendingCandidate { MediaType = "tv", TmdbId = 20 },
    },
};
serviceLookup.FoundByTmdb["movie:10"] = "guid-10";
serviceLookup.FoundByTmdb["tv:20"] = "guid-20";

TrendingRefreshResult refreshed = await service.RefreshAsync(
    true,
    CancellationToken.None);
Check("refresh configurado e alcancavel",
    refreshed.Configured && refreshed.Reachable, refreshed.Error ?? "null");
Check("refresh devolve contadores",
    refreshed.Candidates == 2 && refreshed.Matched == 2,
    $"{refreshed.Candidates}/{refreshed.Matched}");
Check("refresh grava o cache",
    serviceStore.Cache?.Items.Select(item => item.ItemId)
        .SequenceEqual(new[] { "guid-10", "guid-20" }) == true,
    string.Join(",", serviceStore.Cache?.Items.Select(item => item.ItemId) ?? Array.Empty<string>()));
Check("refresh atualiza a data",
    serviceStore.Cache?.UpdatedAt > DateTimeOffset.UtcNow.AddMinutes(-1));

var manyCandidates = Enumerable.Range(1, 150)
    .Select(i => new TrendingCandidate { MediaType = "movie", TmdbId = 1000 + i })
    .ToList();

foreach (TrendingCandidate candidate in manyCandidates)
{
    serviceLookup.FoundByTmdb[$"movie:{candidate.TmdbId}"] = $"guid-r{candidate.TmdbId}";
}

serviceSeerr.Result = new SeerrTrendingFetchResult { Candidates = manyCandidates };
TrendingRefreshResult limited = await service.RefreshAsync(true, CancellationToken.None);
Check("refresh corta o cache em 100",
    limited.Candidates == 150 &&
    limited.Matched == 100 &&
    serviceStore.Cache?.Items.Count == 100,
    $"{limited.Candidates}/{limited.Matched}/{serviceStore.Cache?.Items.Count}");

int callsAfterRefresh = serviceSeerr.Calls;
TrendingRefreshResult skipped = await service.RefreshAsync(
    false,
    CancellationToken.None);
Check("tarefa pula cache fresco",
    skipped.Reachable && serviceSeerr.Calls == callsAfterRefresh,
    serviceSeerr.Calls.ToString());

serviceStore.Cache!.SourceHash = "outra-fonte";
await service.RefreshAsync(false, CancellationToken.None);
Check("fonte diferente forca a atualizacao",
    serviceSeerr.Calls == callsAfterRefresh + 1,
    serviceSeerr.Calls.ToString());

serviceConfig.TrendingEnabled = false;
int callsBeforeDisabled = serviceSeerr.Calls;
TrendingRefreshResult disabled = await service.RefreshAsync(false, CancellationToken.None);
Check("tarefa desligada nao chama o seerr",
    !disabled.Configured && serviceSeerr.Calls == callsBeforeDisabled,
    serviceSeerr.Calls.ToString());
Check("tarefa desligada devolve disabled", disabled.Error == "disabled", disabled.Error ?? "null");
serviceConfig.TrendingEnabled = true;

serviceSecrets.Key = null;
serviceConfig.TrendingApiKey = "chave-so-na-config";
int callsBeforeMissingStoreKey = serviceSeerr.Calls;
TrendingRefreshResult semChaveNoStore = await service.RefreshAsync(
    true,
    CancellationToken.None);
Check("chave so na config nao configura o servico",
    !semChaveNoStore.Configured &&
    semChaveNoStore.Error == "configure first" &&
    serviceSeerr.Calls == callsBeforeMissingStoreKey,
    semChaveNoStore.Error ?? "null");
serviceConfig.TrendingApiKey = string.Empty;

serviceSecrets.Key = "chave-de-teste";
serviceStore.Cache = new TrendingCache
{
    SourceHash = serviceHash,
    UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1),
    Items = new List<TrendingItem>
    {
        new() { MediaType = "movie", TmdbId = 10, ItemId = "guid-10" },
    },
};
int callsBeforeKeyChange = serviceSeerr.Calls;
serviceSecrets.Key = "outra-chave-de-teste";
await service.RefreshAsync(false, CancellationToken.None);
Check("trocar a chave do store invalida o cache",
    serviceSeerr.Calls == callsBeforeKeyChange + 1,
    serviceSeerr.Calls.ToString());
serviceSecrets.Key = "chave-de-teste";

serviceStore.Cache = new TrendingCache
{
    SourceHash = serviceHash,
    UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1),
    Items = new List<TrendingItem>
    {
        new() { MediaType = "movie", TmdbId = 10, ItemId = "guid-10" },
    },
};
serviceSeerr.Result = new SeerrTrendingFetchResult { Error = "HTTP 401" };
TrendingRefreshResult failed = await service.RefreshAsync(
    true,
    CancellationToken.None);
Check("falha do seerr nao derruba o cache",
    !failed.Reachable && failed.Error == "HTTP 401" && serviceStore.Cache.Items.Count == 1,
    failed.Error ?? "null");

{
    var movie = new Movie { Id = Guid.NewGuid() };
    movie.ProviderIds["Tmdb"] = "123";
    ILibraryManager library = DispatchProxy.Create<ILibraryManager, FakeLibraryManager>();
    var libraryState = (FakeLibraryManager)(object)library;
    libraryState.Items.Add(movie);
    libraryState.VisibleItem = null;
    IUserManager users = DispatchProxy.Create<IUserManager, FakeUserManager>();
    var usersState = (FakeUserManager)(object)users;
    usersState.User = new User("test", "Default", "Default");
    var lookup = new JellyfinTrendingLibraryLookup(library, users);
    TrendingResolution hidden = lookup.Resolve(
        new TrendingItem
        {
            MediaType = "movie",
            TmdbId = 123,
            ItemId = Guid.NewGuid().ToString("D"),
        },
        Guid.NewGuid());
    Check("busca por tmdb sem visibilidade fica oculta",
        hidden.Visibility == TrendingVisibility.Hidden && hidden.Item is null);
    Check("busca por tmdb revalida pelo usuario",
        libraryState.LastVisibilityCheck == movie.Id,
        libraryState.LastVisibilityCheck?.ToString() ?? "sem consulta");
}

{
    ILibraryManager library = DispatchProxy.Create<ILibraryManager, FakeLibraryManager>();
    IUserManager users = DispatchProxy.Create<IUserManager, FakeUserManager>();
    var usersState = (FakeUserManager)(object)users;
    usersState.User = null;
    var lookup = new JellyfinTrendingLibraryLookup(library, users);
    var cached = new TrendingItem
    {
        MediaType = "movie",
        TmdbId = 123,
        ItemId = Guid.NewGuid().ToString("D"),
    };
    Check("usuario desconhecido fica oculto",
        lookup.Resolve(cached, Guid.NewGuid()).Visibility == TrendingVisibility.Hidden);
    IUserManager emptyUsers = DispatchProxy.Create<IUserManager, FakeUserManager>();
    var emptyState = (FakeUserManager)(object)emptyUsers;
    var emptyLookup = new JellyfinTrendingLibraryLookup(library, emptyUsers);
    Check("usuario vazio nao consulta o gerenciador",
        emptyLookup.Resolve(cached, Guid.Empty).Visibility == TrendingVisibility.Hidden &&
        emptyState.Calls == 0,
        emptyState.Calls.ToString());
}

{
    var movie = new Movie { Id = Guid.NewGuid() };
    movie.ProviderIds["Tmdb"] = "321";
    ILibraryManager library = DispatchProxy.Create<ILibraryManager, FakeLibraryManager>();
    var libraryState = (FakeLibraryManager)(object)library;
    libraryState.Items.Add(movie);
    IUserManager users = DispatchProxy.Create<IUserManager, FakeUserManager>();
    var lookup = new JellyfinTrendingLibraryLookup(library, users);
    string? foundId = lookup.FindItemId(new TrendingCandidate
    {
        MediaType = "movie",
        TmdbId = 321,
    });
    Check("item encontrado sai sem hifen",
        foundId == movie.Id.ToString("N"),
        foundId ?? "null");
    Check("item encontrado usa o formato do jellyfin",
        foundId?.Contains('-') == false,
        foundId ?? "null");
}

{
    var movie = new Movie { Id = Guid.NewGuid() };
    movie.ProviderIds["Tmdb"] = "654";
    ILibraryManager library = DispatchProxy.Create<ILibraryManager, FakeLibraryManager>();
    var libraryState = (FakeLibraryManager)(object)library;
    libraryState.Items.Add(movie);
    libraryState.ExistingItem = movie;
    libraryState.VisibleItem = movie;
    IUserManager users = DispatchProxy.Create<IUserManager, FakeUserManager>();
    var usersState = (FakeUserManager)(object)users;
    usersState.User = new User("test", "Default", "Default");
    var lookup = new JellyfinTrendingLibraryLookup(library, users);
    TrendingResolution resolution = lookup.Resolve(
        new TrendingItem
        {
            MediaType = "movie",
            TmdbId = 654,
            ItemId = movie.Id.ToString("D"),
        },
        Guid.NewGuid());
    Check("cache antigo com hifen resolve",
        resolution.Visibility == TrendingVisibility.Visible &&
        resolution.Item?.ItemId == movie.Id.ToString("N"),
        resolution.Item?.ItemId ?? "sem item");
    Check("cache antigo com hifen e migrado",
        resolution.ItemIdChanged,
        resolution.ItemIdChanged.ToString());
}

{
    var movie = new Movie { Id = Guid.NewGuid() };
    movie.ProviderIds["Tmdb"] = "987";
    ILibraryManager library = DispatchProxy.Create<ILibraryManager, FakeLibraryManager>();
    var libraryState = (FakeLibraryManager)(object)library;
    libraryState.Items.Add(movie);
    libraryState.VisibleItem = movie;
    IUserManager users = DispatchProxy.Create<IUserManager, FakeUserManager>();
    var usersState = (FakeUserManager)(object)users;
    usersState.User = new User("test", "Default", "Default");
    var lookup = new JellyfinTrendingLibraryLookup(library, users);
    TrendingResolution resolution = lookup.Resolve(
        new TrendingItem
        {
            MediaType = "movie",
            TmdbId = 987,
            ItemId = "sem-guid",
        },
        Guid.NewGuid());
    Check("busca por tmdb devolve sem hifen",
        resolution.Visibility == TrendingVisibility.Visible &&
        resolution.Item?.ItemId == movie.Id.ToString("N"),
        resolution.Item?.ItemId ?? "sem item");
}

{
    string pasta = CriarPastaDeTeste("mediabar-config");
    try
    {
        (IApplicationPaths paths, FakeApplicationPaths pathsState) = CriarPaths(pasta);
        string xml = Path.Combine(
            pathsState.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xml, XmlDeConfiguracao("http://seerr:5055", MediaBarState.Disabled));

        (IXmlSerializer serializer, FakeXmlSerializer xmlState) =
            CriarXmlSerializer(new ForeignConfiguration());
        IPluginManager manager = DispatchProxy.Create<IPluginManager, FakePluginManager>();
        MediaBarPlugin plugin = CriarPlugin(paths, serializer, manager);

        Check("configuracao lida do xml sem o serializador do jellyfin",
            MediaBarPlugin.GetConfiguration().TrendingUrl == "http://seerr:5055" &&
            MediaBarPlugin.GetConfiguration().Enabled == MediaBarState.Disabled &&
            xmlState.DeserializeCalls == 0,
            $"{MediaBarPlugin.GetConfiguration().TrendingUrl} / {xmlState.DeserializeCalls}");

        bool estrangeiraLancou = false;
        try
        {
            plugin.UpdateConfiguration(new ForeignConfiguration());
        }
        catch (InvalidCastException)
        {
            estrangeiraLancou = true;
        }

        Check("configuracao estrangeira e ignorada",
            !estrangeiraLancou &&
            MediaBarPlugin.GetConfiguration().TrendingUrl == "http://seerr:5055" &&
            xmlState.SerializeCalls == 0,
            $"lancou={estrangeiraLancou} url={MediaBarPlugin.GetConfiguration().TrendingUrl}");

        Check("provider usa a configuracao do xml",
            new PluginTrendingConfigurationProvider().Current.TrendingUrl == "http://seerr:5055",
            new PluginTrendingConfigurationProvider().Current.TrendingUrl);

        var controller = new MediaBarController(null, manager, NullLogger<MediaBarPlugin>.Instance);
        ActionResult<WebConfig> webConfig = controller.GetWebConfig();
        Check("GetWebConfig devolve a configuracao",
            webConfig.Result is OkObjectResult ok && ok.Value is WebConfig,
            webConfig.Result?.GetType().Name ?? "null");

        string paginaHtml = TransformationPatches.IndexHtml(new PatchRequestPayload
        {
            Contents = "<html><head></head><body></body></html>",
        });
        Check("IndexHtml usa a configuracao do xml",
            paginaHtml.Contains("slideshowpure.js", StringComparison.Ordinal) &&
            paginaHtml.Contains("\"Enabled\":\"Disabled\"", StringComparison.Ordinal),
            paginaHtml.Length > 200 ? "ok" : paginaHtml);

        plugin.UpdateConfiguration(new PluginConfiguration { TrendingUrl = "http://novo:5055" });
        Check("configuracao desta versao e salva",
            MediaBarPlugin.GetConfiguration().TrendingUrl == "http://novo:5055" &&
            File.ReadAllText(xml).Contains("http://novo:5055", StringComparison.Ordinal) &&
            File.Exists(xml + ".bak") &&
            File.ReadAllText(xml + ".bak").Contains("http://seerr:5055", StringComparison.Ordinal) &&
            xmlState.SerializeCalls == 0,
            $"url={MediaBarPlugin.GetConfiguration().TrendingUrl} serialize={xmlState.SerializeCalls}");
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}

{
    string pasta = CriarPastaDeTeste("mediabar-backup");
    try
    {
        (IApplicationPaths paths, FakeApplicationPaths pathsState) = CriarPaths(pasta);
        string xml = Path.Combine(
            pathsState.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xml, "<?xml version=\"1.0\"?>");
        File.WriteAllText(xml + ".bak", XmlDeConfiguracao("http://backup:5055"));

        (IXmlSerializer serializer, FakeXmlSerializer xmlState) =
            CriarXmlSerializer(new ForeignConfiguration());
        IPluginManager manager = DispatchProxy.Create<IPluginManager, FakePluginManager>();
        _ = CriarPlugin(paths, serializer, manager);

        Check("xml truncado usa o backup",
            MediaBarPlugin.GetConfiguration().TrendingUrl == "http://backup:5055" &&
            xmlState.DeserializeCalls == 0,
            MediaBarPlugin.GetConfiguration().TrendingUrl);
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}

{
    string pasta = CriarPastaDeTeste("mediabar-remocao");
    try
    {
        (IApplicationPaths paths, FakeApplicationPaths pathsState) = CriarPaths(pasta);
        (IXmlSerializer serializer, _) = CriarXmlSerializer(null);
        IPluginManager manager = DispatchProxy.Create<IPluginManager, FakePluginManager>();
        var managerState = (FakePluginManager)(object)manager;
        MediaBarPlugin plugin = CriarPlugin(paths, serializer, manager);

        LocalPlugin atual = CriarEntrada(
            Path.Combine(pathsState.PluginsPath!, "Media Bar Plus_3.4.1.0"),
            plugin.Id,
            "3.4.1.0",
            "Media Bar Plus",
            plugin);
        LocalPlugin antiga = CriarEntrada(
            Path.Combine(pathsState.PluginsPath!, "Media Bar+_3.1.0.0"),
            plugin.Id,
            "3.1.0.0",
            "Media Bar+");

        managerState.Plugins.Add(antiga);
        managerState.Plugins.Add(atual);
        MediaBarPlugin.RemoveOlderVersions(manager, NullLogger<MediaBarPlugin>.Instance);
        Check("remove so a versao antiga",
            managerState.Removed.Count == 1 &&
            managerState.Removed[0].Version == Version.Parse("3.1.0.0") &&
            managerState.Plugins.Contains(atual) &&
            atual.RestartRequired &&
            atual.Manifest.Status == PluginStatus.Active,
            $"{managerState.Removed.Count} / {atual.RestartRequired} / {atual.Manifest.Status}");

        managerState.Plugins.Clear();
        managerState.Removed.Clear();
        LocalPlugin outroId = CriarEntrada(
            Path.Combine(pathsState.PluginsPath!, "Outro_3.1.0.0"),
            Guid.NewGuid(),
            "3.1.0.0",
            "Outro");
        managerState.Plugins.Add(atual);
        managerState.Plugins.Add(outroId);
        MediaBarPlugin.RemoveOlderVersions(manager, NullLogger<MediaBarPlugin>.Instance);
        Check("outro id nao e removido",
            managerState.Removed.Count == 0,
            managerState.Removed.Count.ToString());

        managerState.Plugins.Clear();
        managerState.Removed.Clear();
        LocalPlugin propriaTresPartes = CriarEntrada(
            Path.Combine(pathsState.PluginsPath!, "Media Bar Plus_3.4.1"),
            plugin.Id,
            "3.4.1",
            "Media Bar Plus");
        managerState.Plugins.Add(atual);
        managerState.Plugins.Add(propriaTresPartes);
        MediaBarPlugin.RemoveOlderVersions(manager, NullLogger<MediaBarPlugin>.Instance);
        Check("propria versao de tres partes nao e removida",
            managerState.Removed.Count == 0,
            managerState.Removed.Count.ToString());

        managerState.Plugins.Clear();
        managerState.Removed.Clear();
        LocalPlugin maior = CriarEntrada(
            Path.Combine(pathsState.PluginsPath!, "Media Bar Plus_3.4.1.1"),
            plugin.Id,
            "3.4.1.1",
            "Media Bar Plus");
        managerState.Plugins.Add(atual);
        managerState.Plugins.Add(maior);
        MediaBarPlugin.RemoveOlderVersions(manager, NullLogger<MediaBarPlugin>.Instance);
        Check("versao maior nao e removida",
            managerState.Removed.Count == 0,
            managerState.Removed.Count.ToString());

        managerState.Plugins.Clear();
        managerState.Removed.Clear();
        LocalPlugin versaoInvalida = CriarEntrada(
            Path.Combine(pathsState.PluginsPath!, "Media Bar Plus_invalida"),
            plugin.Id,
            "abc",
            "Media Bar Plus");
        managerState.Plugins.Add(atual);
        managerState.Plugins.Add(versaoInvalida);
        bool invalidaLancou = false;
        try
        {
            MediaBarPlugin.RemoveOlderVersions(manager, NullLogger<MediaBarPlugin>.Instance);
        }
        catch (Exception)
        {
            invalidaLancou = true;
        }

        Check("versao invalida nao e removida",
            !invalidaLancou && managerState.Removed.Count == 0,
            $"lancou={invalidaLancou} removidas={managerState.Removed.Count}");

        managerState.Plugins.Clear();
        managerState.Removed.Clear();
        managerState.RemoveResult = false;
        atual.RestartRequired = false;
        LocalPlugin antigaComFalha = CriarEntrada(
            Path.Combine(pathsState.PluginsPath!, "Media Bar+_3.1.0.0"),
            plugin.Id,
            "3.1.0.0",
            "Media Bar+");
        managerState.Plugins.Add(antigaComFalha);
        managerState.Plugins.Add(atual);
        MediaBarPlugin.RemoveOlderVersions(manager, NullLogger<MediaBarPlugin>.Instance);
        Check("falha ao remover restaura o status",
            managerState.Removed.Count == 0 &&
            antigaComFalha.Manifest.Status == PluginStatus.Active &&
            atual.Manifest.Status == PluginStatus.Active &&
            !atual.RestartRequired,
            $"removidas={managerState.Removed.Count} status={antigaComFalha.Manifest.Status} restart={atual.RestartRequired}");
        managerState.RemoveResult = true;
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}

{
    string pasta = CriarPastaDeTeste("mediabar-startup");
    try
    {
        (IApplicationPaths paths, FakeApplicationPaths pathsState) = CriarPaths(pasta);
        string xml = Path.Combine(
            pathsState.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xml, XmlDeConfiguracao("http://seerr:5055"));

        (IXmlSerializer serializer, _) = CriarXmlSerializer(null);
        IPluginManager manager = DispatchProxy.Create<IPluginManager, FakePluginManager>();
        var managerState = (FakePluginManager)(object)manager;
        managerState.InstalledId = originalMediaBarId;
        MediaBarPlugin plugin = CriarPlugin(paths, serializer, manager);

        LocalPlugin atual = CriarEntrada(
            Path.Combine(pathsState.PluginsPath!, "Media Bar Plus_3.2.0.0"),
            plugin.Id,
            "3.2.0.0",
            "Media Bar Plus",
            plugin);
        LocalPlugin antiga = CriarEntrada(
            Path.Combine(pathsState.PluginsPath!, "Media Bar+_3.1.0.0"),
            plugin.Id,
            "3.1.0.0",
            "Media Bar+");
        managerState.Plugins.Add(antiga);
        managerState.Plugins.Add(atual);

        var startup = new StartupService(
            null!,
            NullLogger<MediaBarPlugin>.Instance,
            null!,
            null!,
            manager);
        startup.ExecuteAsync(new Progress<double>(), CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        Check("startup remove antes de avisar",
            managerState.Removed.Count == 1 &&
            managerState.Calls.Count >= 2 &&
            managerState.Calls[0].StartsWith("RemovePlugin", StringComparison.Ordinal) &&
            managerState.Calls[1].StartsWith("GetPlugin", StringComparison.Ordinal),
            string.Join(" | ", managerState.Calls));

        Check("startup mantem a configuracao do xml",
            MediaBarPlugin.GetConfiguration().TrendingUrl == "http://seerr:5055",
            MediaBarPlugin.GetConfiguration().TrendingUrl);
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}
// --- Segredo da API do Seerr (3.2.0.0) ---

{
    string pasta = CriarPastaDeTeste("mediabar-segredo-store");
    try
    {
        (IApplicationPaths paths, FakeApplicationPaths state) = CriarPaths(pasta);
        string pastaSegredo = Path.Combine(state.DataPath!, "MediaBarPlus");
        string arquivo = Path.Combine(pastaSegredo, "seerr-api-key");
        var store = new SeerrApiKeyStore(paths, NullLogger<SeerrApiKeyStore>.Instance);

        Check("segredo ausente devolve Absent",
            store.Read() is { Status: SeerrApiKeyStatus.Absent, Key: null },
            store.Read().Status.ToString());

        Directory.CreateDirectory(pastaSegredo);
        File.WriteAllText(arquivo, "  chave-presente  ");
        SeerrApiKeySnapshot presente = store.Read();
        Check("segredo presente devolve a chave trimada",
            presente.Status == SeerrApiKeyStatus.Present && presente.Key == "chave-presente",
            presente.Key ?? "null");
        Check("snapshot nao mostra a chave no texto",
            !presente.ToString().Contains("chave-presente", StringComparison.Ordinal),
            presente.ToString());

        File.WriteAllText(arquivo, "   ");
        Check("segredo vazio devolve Absent",
            store.Read().Status == SeerrApiKeyStatus.Absent,
            store.Read().Status.ToString());

        File.WriteAllText(arquivo, new string('a', SeerrApiKeyStore.MaxKeyLength + 1));
        Check("segredo maior que o limite vira Unreadable",
            store.Read().Status == SeerrApiKeyStatus.Unreadable,
            store.Read().Status.ToString());

        File.WriteAllText(arquivo, "chave\ncom-controle");
        Check("segredo com controle vira Unreadable",
            store.Read().Status == SeerrApiKeyStatus.Unreadable,
            store.Read().Status.ToString());

        File.WriteAllBytes(arquivo, new byte[] { 0x61, 0xFF, 0x62 });
        Check("segredo com utf-8 invalido vira Unreadable",
            store.Read().Status == SeerrApiKeyStatus.Unreadable,
            store.Read().Status.ToString());

        File.WriteAllText(arquivo, "chave", Encoding.Unicode);
        Check("segredo em utf-16 vira Unreadable",
            store.Read().Status == SeerrApiKeyStatus.Unreadable,
            store.Read().Status.ToString());

        File.WriteAllBytes(
            arquivo,
            new byte[] { 0xEF, 0xBB, 0xBF }
                .Concat(Encoding.UTF8.GetBytes("chave-com-bom"))
                .ToArray());
        SeerrApiKeySnapshot comBom = store.Read();
        Check("segredo com bom utf-8 e lido sem o bom",
            comBom.Status == SeerrApiKeyStatus.Present && comBom.Key == "chave-com-bom",
            comBom.Key ?? "null");

        File.Delete(arquivo);
        Directory.CreateDirectory(arquivo);
        Check("diretorio no lugar do segredo vira Unreadable",
            store.Read().Status == SeerrApiKeyStatus.Unreadable,
            store.Read().Status.ToString());
        Directory.Delete(arquivo);

        store.SetKey("chave-nova");
        Check("SetKey grava a chave e cria o arquivo",
            File.Exists(arquivo) && store.Read().Key == "chave-nova",
            store.Read().Key ?? "null");

        if (!OperatingSystem.IsWindows())
        {
            Check("SetKey cria o arquivo com 0600",
                File.GetUnixFileMode(arquivo) ==
                    (UnixFileMode.UserRead | UnixFileMode.UserWrite),
                File.GetUnixFileMode(arquivo).ToString());
        }

        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                arquivo,
                UnixFileMode.UserRead |
                UnixFileMode.UserWrite |
                UnixFileMode.GroupRead |
                UnixFileMode.OtherRead);
            store.SetKey("chave-corrigida");
            Check("SetKey corrige arquivo 0644 para 0600",
                File.GetUnixFileMode(arquivo) ==
                    (UnixFileMode.UserRead | UnixFileMode.UserWrite),
                File.GetUnixFileMode(arquivo).ToString());
        }

        string temporarioOrfao = Path.Combine(pastaSegredo, "seerr-api-key.orfao.tmp");
        File.WriteAllText(temporarioOrfao, "lixo");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                temporarioOrfao,
                UnixFileMode.UserRead |
                UnixFileMode.UserWrite |
                UnixFileMode.GroupRead |
                UnixFileMode.OtherRead);
        }

        store.SetKey("chave-limpa");
        if (!OperatingSystem.IsWindows())
        {
            Check("SetKey deixa o final 0600 mesmo com temporario 0644",
                File.GetUnixFileMode(arquivo) ==
                    (UnixFileMode.UserRead | UnixFileMode.UserWrite),
                File.GetUnixFileMode(arquivo).ToString());
        }

        Check("SetKey remove o temporario orfao",
            !File.Exists(temporarioOrfao));

        Check("SetKey recusa chave acima de 512",
            Lancou<ArgumentException>(() =>
                store.SetKey(new string('a', SeerrApiKeyStore.MaxKeyLength + 1))) &&
            store.Read().Key == "chave-limpa",
            store.Read().Key ?? "null");

        Check("SetKey recusa controle antes do trim",
            Lancou<ArgumentException>(() => store.SetKey("chave-limpada\n")) &&
            store.Read().Key == "chave-limpa",
            store.Read().Key ?? "null");

        store.SetKey("   ");
        Check("SetKey em branco apaga a chave",
            store.Read().Status == SeerrApiKeyStatus.Absent && !File.Exists(arquivo),
            store.Read().Status.ToString());

        store.SetKey("para-apagar");
        File.WriteAllText(temporarioOrfao, "lixo");
        store.Clear();
        Check("Clear apaga o arquivo e os temporarios",
            !File.Exists(arquivo) &&
            !File.Exists(temporarioOrfao) &&
            store.Read().Status == SeerrApiKeyStatus.Absent,
            store.Read().Status.ToString());

        if (!OperatingSystem.IsWindows() && Environment.UserName != "root")
        {
            store.SetKey("chave-protegida");
            UnixFileMode modoOriginal = File.GetUnixFileMode(pastaSegredo);
            File.SetUnixFileMode(
                pastaSegredo,
                UnixFileMode.UserRead | UnixFileMode.UserExecute);
            bool clearFalhou = false;
            try
            {
                store.Clear();
            }
            catch (IOException)
            {
                clearFalhou = true;
            }
            catch (UnauthorizedAccessException)
            {
                clearFalhou = true;
            }
            finally
            {
                File.SetUnixFileMode(pastaSegredo, modoOriginal);
            }

            Check("Clear falha quando nao consegue apagar e mantem a chave",
                clearFalhou && store.Read().Key == "chave-protegida",
                clearFalhou ? "chave sumiu" : "Clear nao falhou");
        }

        string[] concorrentes = Enumerable.Range(0, 10)
            .Select(i => $"chave-{i:D2}")
            .ToArray();
        var tarefas = new List<Task>();
        foreach (string chave in concorrentes)
        {
            tarefas.Add(Task.Run(() => store.SetKey(chave)));
            tarefas.Add(Task.Run(() => _ = store.Read()));
        }

        await Task.WhenAll(tarefas);
        SeerrApiKeySnapshot final = store.Read();
        Check("escritas concorrentes deixam uma chave inteira",
            final.Status == SeerrApiKeyStatus.Present &&
            final.Key is not null &&
            concorrentes.Contains(final.Key, StringComparer.Ordinal),
            final.Key ?? "null");

        var logger = new RecordingLogger<SeerrApiKeyStore>();
        var storeComLog = new SeerrApiKeyStore(paths, logger);
        string chaveLog = "chave-secreta-de-32-caracteres-ok";
        storeComLog.SetKey(chaveLog);
        _ = storeComLog.Read();
        File.WriteAllText(arquivo, "chave\ncom-controle");
        _ = storeComLog.Read();
        storeComLog.Clear();
        bool vazou = logger.Messages.Any(message =>
            message.Contains(chaveLog, StringComparison.Ordinal) ||
            message.Contains(chaveLog[..8], StringComparison.Ordinal));
        Check("logs do segredo nao tem a chave nem pedaco dela",
            !vazou,
            vazou ? "chave no log" : "ok");
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}

// --- Migracao da chave legada (3.1.x) ---

{
    string pasta = CriarPastaDeTeste("mediabar-segredo-migracao");
    try
    {
        (IApplicationPaths paths, FakeApplicationPaths state) = CriarPaths(pasta);
        string xml = Path.Combine(
            state.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xml, XmlComChave("http://seerr:5055", "chave-antiga"));
        File.WriteAllText(xml + ".bak", XmlComChave("http://backup:5055", "chave-antiga"));

        (IXmlSerializer serializer, _) = CriarXmlSerializer(null);
        IPluginManager manager = DispatchProxy.Create<IPluginManager, FakePluginManager>();
        var store = new FakeSeerrApiKeyStore();
        MediaBarPlugin plugin = CriarPlugin(paths, serializer, manager, store);

        Check("migracao move a chave do xml para o store",
            store.Key == "chave-antiga",
            store.Key ?? "null");
        Check("migracao limpa a chave do xml principal e do backup",
            !File.ReadAllText(xml).Contains("chave-antiga", StringComparison.Ordinal) &&
            !File.ReadAllText(xml + ".bak").Contains("chave-antiga", StringComparison.Ordinal),
            File.ReadAllText(xml).Contains("chave-antiga", StringComparison.Ordinal)
                ? "principal com chave"
                : "backup com chave");
        Check("migracao limpa a chave em memoria",
            plugin.Configuration.TrendingApiKey.Length == 0,
            plugin.Configuration.TrendingApiKey);

        MediaBarPlugin plugin2 = CriarPlugin(paths, serializer, manager, store);
        Check("migracao idempotente mantem a chave do store",
            store.Key == "chave-antiga" &&
            plugin2.Configuration.TrendingApiKey.Length == 0,
            store.Key ?? "null");

        (IApplicationPaths pathsPresente, FakeApplicationPaths statePresente) =
            CriarPaths(Path.Combine(pasta, "presente"));
        string xmlPresente = Path.Combine(
            statePresente.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xmlPresente, XmlComChave("http://seerr:5055", "chave-antiga"));
        var storePresente = new FakeSeerrApiKeyStore("chave-nova");
        _ = CriarPlugin(
            pathsPresente,
            serializer,
            manager,
            storePresente);
        Check("migracao com store cheio mantem a chave salva",
            storePresente.Key == "chave-nova" &&
            !File.ReadAllText(xmlPresente).Contains("chave-antiga", StringComparison.Ordinal),
            storePresente.Key ?? "null");

        (IApplicationPaths pathsIlegivel, FakeApplicationPaths stateIlegivel) =
            CriarPaths(Path.Combine(pasta, "ilegivel"));
        string xmlIlegivel = Path.Combine(
            stateIlegivel.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xmlIlegivel, XmlComChave("http://seerr:5055", "chave-antiga"));
        var storeIlegivel = new FakeSeerrApiKeyStore { Unreadable = true };
        MediaBarPlugin pluginIlegivel = CriarPlugin(
            pathsIlegivel,
            serializer,
            manager,
            storeIlegivel);
        Check("migracao nao sobrescreve store ilegivel",
            File.ReadAllText(xmlIlegivel).Contains("chave-antiga", StringComparison.Ordinal) &&
            pluginIlegivel.Configuration.TrendingApiKey.Length == 0,
            pluginIlegivel.Configuration.TrendingApiKey);

        (IApplicationPaths pathsFalha, FakeApplicationPaths stateFalha) =
            CriarPaths(Path.Combine(pasta, "falha"));
        string xmlFalha = Path.Combine(
            stateFalha.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xmlFalha, XmlComChave("http://seerr:5055", "chave-antiga"));
        var storeFalha = new FakeSeerrApiKeyStore { FailSet = true };
        MediaBarPlugin pluginFalha = CriarPlugin(
            pathsFalha,
            serializer,
            manager,
            storeFalha);
        Check("migracao com falha de escrita mantem a chave no xml",
            File.ReadAllText(xmlFalha).Contains("chave-antiga", StringComparison.Ordinal) &&
            pluginFalha.Configuration.TrendingApiKey.Length == 0,
            pluginFalha.Configuration.TrendingApiKey);

        Check("save com migracao pendente falha sem apagar a chave",
            Lancou<InvalidOperationException>(() => pluginFalha.UpdateConfiguration(
                new PluginConfiguration { TrendingUrl = "http://novo:5055" })) &&
            File.ReadAllText(xmlFalha).Contains("chave-antiga", StringComparison.Ordinal) &&
            File.ReadAllText(xmlFalha).Contains("http://seerr:5055", StringComparison.Ordinal),
            File.ReadAllText(xmlFalha).Contains("chave-antiga", StringComparison.Ordinal)
                ? "chave mantida"
                : "chave apagada");
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}

{
    string pasta = CriarPastaDeTeste("mediabar-segredo-corrompido");
    try
    {
        (IApplicationPaths paths, FakeApplicationPaths state) = CriarPaths(pasta);
        string xml = Path.Combine(
            state.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xml, "<?xml version=\"1.0\"?>");
        File.WriteAllText(xml + ".bak", XmlComChave("http://backup:5055", "chave-antiga"));

        (IXmlSerializer serializer, _) = CriarXmlSerializer(null);
        IPluginManager manager = DispatchProxy.Create<IPluginManager, FakePluginManager>();
        var store = new FakeSeerrApiKeyStore();
        _ = CriarPlugin(paths, serializer, manager, store);

        Check("xml corrompido usa o backup e migra a chave",
            store.Key == "chave-antiga" &&
            File.ReadAllText(xml).Contains("<PluginConfiguration", StringComparison.Ordinal) &&
            !File.ReadAllText(xml).Contains("chave-antiga", StringComparison.Ordinal) &&
            !File.ReadAllText(xml + ".bak").Contains("chave-antiga", StringComparison.Ordinal),
            store.Key ?? "null");

        (IApplicationPaths pathsDois, FakeApplicationPaths stateDois) =
            CriarPaths(Path.Combine(pasta, "dois"));
        string xmlDois = Path.Combine(
            stateDois.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xmlDois, "<?xml version=\"1.0\"?>");
        File.WriteAllText(xmlDois + ".bak", "<?xml version=\"1.0\"?>");
        _ = CriarPlugin(pathsDois, serializer, manager, new FakeSeerrApiKeyStore());

        Check("xml principal e backup corrompidos nao sao sobrescritos",
            File.ReadAllText(xmlDois) == "<?xml version=\"1.0\"?>" &&
            File.ReadAllText(xmlDois + ".bak") == "<?xml version=\"1.0\"?>",
            "arquivos alterados");
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}

{
    string pasta = CriarPastaDeTeste("mediabar-segredo-save-corrompido");
    try
    {
        (IXmlSerializer serializer, _) = CriarXmlSerializer(null);
        IPluginManager manager = DispatchProxy.Create<IPluginManager, FakePluginManager>();

        (IApplicationPaths paths, FakeApplicationPaths state) =
            CriarPaths(Path.Combine(pasta, "bom"));
        var store = new FakeSeerrApiKeyStore();
        MediaBarPlugin plugin = CriarPlugin(paths, serializer, manager, store);
        string xml = Path.Combine(
            state.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xml, "<?xml version=\"1.0\"?>");
        File.WriteAllText(xml + ".bak", XmlComChave("http://backup:5055", "chave-antiga"));

        plugin.UpdateConfiguration(new PluginConfiguration { TrendingUrl = "http://novo:5055" });

        Check("save com principal corrompido usa o backup como fonte",
            store.Key == "chave-antiga" &&
            File.ReadAllText(xml).Contains("http://novo:5055", StringComparison.Ordinal) &&
            !File.ReadAllText(xml).Contains("chave-antiga", StringComparison.Ordinal) &&
            !File.ReadAllText(xml + ".bak").Contains("chave-antiga", StringComparison.Ordinal),
            store.Key ?? "null");

        (IApplicationPaths pathsFalha, FakeApplicationPaths stateFalha) =
            CriarPaths(Path.Combine(pasta, "falha"));
        var storeFalha = new FakeSeerrApiKeyStore { FailSet = true };
        MediaBarPlugin pluginFalha = CriarPlugin(pathsFalha, serializer, manager, storeFalha);
        string xmlFalha = Path.Combine(
            stateFalha.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xmlFalha, "<?xml version=\"1.0\"?>");
        File.WriteAllText(xmlFalha + ".bak", XmlComChave("http://backup:5055", "chave-antiga"));

        Check("save com principal corrompido e setkey falhando nao grava",
            Lancou<InvalidOperationException>(() => pluginFalha.UpdateConfiguration(
                new PluginConfiguration { TrendingUrl = "http://novo:5055" })) &&
            File.ReadAllText(xmlFalha) == "<?xml version=\"1.0\"?>" &&
            File.ReadAllText(xmlFalha + ".bak").Contains("chave-antiga", StringComparison.Ordinal),
            "arquivos alterados");
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}

{
    string pasta = CriarPastaDeTeste("mediabar-segredo-save");
    try
    {
        (IApplicationPaths paths, FakeApplicationPaths state) = CriarPaths(pasta);
        string xml = Path.Combine(
            state.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xml, XmlComChave("http://seerr:5055", "chave-legada"));

        (IXmlSerializer serializer, _) = CriarXmlSerializer(null);
        IPluginManager manager = DispatchProxy.Create<IPluginManager, FakePluginManager>();
        var store = new FakeSeerrApiKeyStore("chave-salva");
        MediaBarPlugin plugin = CriarPlugin(paths, serializer, manager, store);

        plugin.UpdateConfiguration(new PluginConfiguration
        {
            TrendingUrl = "http://sentinela:5055",
            TrendingApiKey = "chave-do-corpo",
        });

        Check("UpdateConfiguration descarta a chave do corpo",
            !File.ReadAllText(xml).Contains("chave-do-corpo", StringComparison.Ordinal) &&
            !File.ReadAllText(xml).Contains("chave-legada", StringComparison.Ordinal) &&
            !File.ReadAllText(xml).Contains("chave-salva", StringComparison.Ordinal),
            File.ReadAllText(xml));
        Check("UpdateConfiguration guarda o clone sem a chave",
            MediaBarPlugin.GetConfiguration().TrendingUrl == "http://sentinela:5055" &&
            MediaBarPlugin.GetConfiguration().TrendingApiKey.Length == 0,
            MediaBarPlugin.GetConfiguration().TrendingApiKey);
        Check("UpdateConfiguration nao mexe no arquivo do segredo",
            store.Key == "chave-salva",
            store.Key ?? "null");

        var original = new PluginConfiguration { TrendingApiKey = "chave-original" };
        PluginConfiguration clone = original.WithoutSecrets();
        Check("WithoutSecrets nao muta o original e zera o clone",
            original.TrendingApiKey == "chave-original" &&
            clone.TrendingApiKey.Length == 0 &&
            !ReferenceEquals(original, clone),
            clone.TrendingApiKey);
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}

{
    string pasta = CriarPastaDeTeste("mediabar-segredo-copia");
    try
    {
        (IXmlSerializer serializer, _) = CriarXmlSerializer(null);
        IPluginManager manager = DispatchProxy.Create<IPluginManager, FakePluginManager>();

        (IApplicationPaths pathsAusente, FakeApplicationPaths stateAusente) =
            CriarPaths(Path.Combine(pasta, "ausente"));
        var storeAusente = new FakeSeerrApiKeyStore();
        _ = CriarPlugin(pathsAusente, serializer, manager, storeAusente);
        string xmlAusente = Path.Combine(
            stateAusente.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xmlAusente, XmlComChave("http://seerr:5055", "chave-copia"));
        File.WriteAllText(xmlAusente + ".bak", XmlComChave("http://backup:5055", "chave-copia"));
        MediaBarPlugin.RemoveOlderVersions(manager, NullLogger<MediaBarPlugin>.Instance);

        Check("copia do backup migra e sanitiza principal e backup",
            storeAusente.Key == "chave-copia" &&
            !File.ReadAllText(xmlAusente).Contains("chave-copia", StringComparison.Ordinal) &&
            !File.ReadAllText(xmlAusente + ".bak").Contains("chave-copia", StringComparison.Ordinal),
            storeAusente.Key ?? "null");

        (IApplicationPaths pathsPresente, FakeApplicationPaths statePresente) =
            CriarPaths(Path.Combine(pasta, "presente"));
        var storePresente = new FakeSeerrApiKeyStore("chave-nova");
        _ = CriarPlugin(pathsPresente, serializer, manager, storePresente);
        string xmlPresente = Path.Combine(
            statePresente.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xmlPresente, XmlComChave("http://seerr:5055", "chave-copia"));
        File.WriteAllText(xmlPresente + ".bak", XmlComChave("http://backup:5055", "chave-copia"));
        MediaBarPlugin.RemoveOlderVersions(manager, NullLogger<MediaBarPlugin>.Instance);

        Check("copia do backup com store cheio sanitiza os dois xmls",
            storePresente.Key == "chave-nova" &&
            !File.ReadAllText(xmlPresente).Contains("chave-copia", StringComparison.Ordinal) &&
            !File.ReadAllText(xmlPresente + ".bak").Contains("chave-copia", StringComparison.Ordinal),
            storePresente.Key ?? "null");

        (IApplicationPaths pathsIlegivel, FakeApplicationPaths stateIlegivel) =
            CriarPaths(Path.Combine(pasta, "ilegivel"));
        var storeIlegivel = new FakeSeerrApiKeyStore { Unreadable = true };
        _ = CriarPlugin(pathsIlegivel, serializer, manager, storeIlegivel);
        string xmlIlegivel = Path.Combine(
            stateIlegivel.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xmlIlegivel, XmlComChave("http://seerr:5055", "chave-copia"));
        File.WriteAllText(xmlIlegivel + ".bak", XmlComChave("http://backup:5055", "chave-copia"));
        MediaBarPlugin.RemoveOlderVersions(manager, NullLogger<MediaBarPlugin>.Instance);

        Check("copia do backup com store ilegivel nao copia",
            File.ReadAllText(xmlIlegivel).Contains("chave-copia", StringComparison.Ordinal) &&
            File.ReadAllText(xmlIlegivel + ".bak").Contains("chave-copia", StringComparison.Ordinal),
            "arquivos alterados");

        (IApplicationPaths pathsNulo, FakeApplicationPaths stateNulo) =
            CriarPaths(Path.Combine(pasta, "nulo"));
        _ = CriarPlugin(pathsNulo, serializer, manager);
        string xmlNulo = Path.Combine(
            stateNulo.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        File.WriteAllText(xmlNulo, XmlComChave("http://seerr:5055", "chave-copia"));
        File.WriteAllText(xmlNulo + ".bak", XmlComChave("http://backup:5055", "chave-copia"));
        MediaBarPlugin.RemoveOlderVersions(manager, NullLogger<MediaBarPlugin>.Instance);

        Check("copia do backup sem store nao apaga a chave",
            File.ReadAllText(xmlNulo).Contains("chave-copia", StringComparison.Ordinal) &&
            File.ReadAllText(xmlNulo + ".bak").Contains("chave-copia", StringComparison.Ordinal),
            "arquivos alterados");
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}

// --- Rotas de segredo (somente admin) ---

{
    MethodInfo getSecrets = typeof(MediaBarController).GetMethod("GetSecrets")!;
    MethodInfo setSecrets = typeof(MediaBarController).GetMethod("SetSecrets")!;

    AuthorizeAttribute? getAuthorize = getSecrets.GetCustomAttribute<AuthorizeAttribute>();
    AuthorizeAttribute? setAuthorize = setSecrets.GetCustomAttribute<AuthorizeAttribute>();
    Check("GetSecrets exige elevacao",
        getAuthorize?.Policy == Policies.RequiresElevation,
        getAuthorize?.Policy ?? "sem policy");
    Check("SetSecrets exige elevacao",
        setAuthorize?.Policy == Policies.RequiresElevation,
        setAuthorize?.Policy ?? "sem policy");
    Check("GetSecrets tem a rota certa",
        getSecrets.GetCustomAttribute<HttpGetAttribute>()?.Template == "Secrets",
        getSecrets.GetCustomAttribute<HttpGetAttribute>()?.Template ?? "sem rota");
    Check("SetSecrets tem a rota certa",
        setSecrets.GetCustomAttribute<HttpPostAttribute>()?.Template == "Secrets",
        setSecrets.GetCustomAttribute<HttpPostAttribute>()?.Template ?? "sem rota");

    var comChave = new FakeSeerrApiKeyStore("chave-de-teste");
    MediaBarController controller = CriarController(comChave);
    (int? Status, SeerrSecretsResponse? Body) get = LerResposta(controller.GetSecrets());
    Check("GET Secrets com chave devolve true",
        get.Status == StatusCodes.Status200OK && get.Body?.HasSeerrApiKey == true,
        $"{get.Status} / {get.Body?.HasSeerrApiKey}");
    Check("GET Secrets responde no-store",
        controller.Response.Headers.CacheControl.ToString()
            .Contains("no-store", StringComparison.OrdinalIgnoreCase),
        controller.Response.Headers.CacheControl.ToString());
    string getJson = JsonSerializer.Serialize(get.Body);
    Check("GET Secrets so devolve o booleano",
        getJson == "{\"hasSeerrApiKey\":true}",
        getJson);

    (int? Status, SeerrSecretsResponse? Body) getVazio =
        LerResposta(CriarController(new FakeSeerrApiKeyStore()).GetSecrets());
    Check("GET Secrets sem chave devolve false",
        getVazio.Status == StatusCodes.Status200OK && getVazio.Body?.HasSeerrApiKey == false,
        $"{getVazio.Status} / {getVazio.Body?.HasSeerrApiKey}");

    (int? Status, SeerrSecretsResponse? Body) getIlegivel =
        LerResposta(CriarController(new FakeSeerrApiKeyStore { Unreadable = true }).GetSecrets());
    Check("GET Secrets com store ilegivel devolve false",
        getIlegivel.Status == StatusCodes.Status200OK && getIlegivel.Body?.HasSeerrApiKey == false,
        $"{getIlegivel.Status} / {getIlegivel.Body?.HasSeerrApiKey}");

    (int? Status, SeerrSecretsResponse? Body) getSemStore =
        LerResposta(CriarController(null).GetSecrets());
    (int? Status, SeerrSecretsResponse? Body) postSemStore =
        LerResposta(CriarController(null).SetSecrets(
            new SeerrSecretsRequest { SeerrApiKey = "chave" }));
    Check("rotas de segredo sem store devolvem 503",
        getSemStore.Status == StatusCodes.Status503ServiceUnavailable &&
        postSemStore.Status == StatusCodes.Status503ServiceUnavailable,
        $"{getSemStore.Status} / {postSemStore.Status}");
}

{
    string pasta = CriarPastaDeTeste("mediabar-segredo-rotas-post");
    try
    {
        (IApplicationPaths paths, FakeApplicationPaths state) = CriarPaths(pasta);
        string xml = Path.Combine(
            state.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        (IXmlSerializer serializer, _) = CriarXmlSerializer(null);
        IPluginManager manager = DispatchProxy.Create<IPluginManager, FakePluginManager>();
        var store = new FakeSeerrApiKeyStore();
        MediaBarPlugin plugin = CriarPlugin(paths, serializer, manager, store);
        File.WriteAllText(xml, XmlComChave("http://seerr:5055", "chave-legada"));
        File.WriteAllText(xml + ".bak", XmlComChave("http://backup:5055", "chave-legada"));

        MediaBarController controller = CriarController(store);
        (int? Status, SeerrSecretsResponse? Body) post = LerResposta(
            controller.SetSecrets(new SeerrSecretsRequest { SeerrApiKey = "chave-nova" }));
        Check("POST Secrets grava a chave nova",
            post.Status == StatusCodes.Status200OK &&
            post.Body?.HasSeerrApiKey == true &&
            store.Key == "chave-nova",
            $"{post.Status} / {store.Key}");
        Check("POST Secrets sanitiza o xml legado",
            !File.ReadAllText(xml).Contains("chave-legada", StringComparison.Ordinal) &&
            !File.ReadAllText(xml + ".bak").Contains("chave-legada", StringComparison.Ordinal),
            "xml com chave legada");
        Check("POST Secrets responde no-store",
            controller.Response.Headers.CacheControl.ToString()
                .Contains("no-store", StringComparison.OrdinalIgnoreCase),
            controller.Response.Headers.CacheControl.ToString());

        MediaBarController controllerBranco = CriarController(store);
        (int? Status, SeerrSecretsResponse? Body) branco = LerResposta(
            controllerBranco.SetSecrets(new SeerrSecretsRequest { SeerrApiKey = "   " }));
        Check("POST Secrets em branco mantem a chave",
            branco.Status == StatusCodes.Status200OK &&
            branco.Body?.HasSeerrApiKey == true &&
            store.Key == "chave-nova",
            $"{branco.Status} / {store.Key}");

        MediaBarController controller512 = CriarController(store);
        string chave512 = new string('a', SeerrApiKeyStore.MaxKeyLength);
        (int? Status, SeerrSecretsResponse? Body) exato = LerResposta(
            controller512.SetSecrets(new SeerrSecretsRequest { SeerrApiKey = chave512 }));
        Check("POST Secrets aceita 512 caracteres",
            exato.Status == StatusCodes.Status200OK && store.Key == chave512,
            exato.Status?.ToString() ?? "sem status");

        MediaBarController controller513 = CriarController(store);
        (int? Status, SeerrSecretsResponse? Body) longo = LerResposta(
            controller513.SetSecrets(
                new SeerrSecretsRequest { SeerrApiKey = chave512 + "a" }));
        Check("POST Secrets recusa 513 caracteres",
            longo.Status == StatusCodes.Status400BadRequest &&
            store.Key == chave512,
            longo.Status?.ToString() ?? "sem status");

        MediaBarController controllerControle = CriarController(store);
        (int? Status, SeerrSecretsResponse? Body) controle = LerResposta(
            controllerControle.SetSecrets(
                new SeerrSecretsRequest { SeerrApiKey = "chave\ncom-controle" }));
        Check("POST Secrets recusa caractere de controle",
            controle.Status == StatusCodes.Status400BadRequest &&
            store.Key == chave512,
            controle.Status?.ToString() ?? "sem status");

        MediaBarController controllerNulo = CriarController(store);
        (int? Status, SeerrSecretsResponse? Body) nulo =
            LerResposta(controllerNulo.SetSecrets(null));
        Check("POST Secrets sem corpo devolve 400",
            nulo.Status == StatusCodes.Status400BadRequest &&
            store.Key == chave512,
            nulo.Status?.ToString() ?? "sem status");

        var storeIo = new FakeSeerrApiKeyStore("antiga") { FailSet = true };
        MediaBarController controllerIo = CriarController(storeIo);
        (int? Status, SeerrSecretsResponse? Body) io = LerResposta(
            controllerIo.SetSecrets(new SeerrSecretsRequest { SeerrApiKey = "nova" }));
        Check("POST Secrets com falha de io devolve 500",
            io.Status == StatusCodes.Status500InternalServerError &&
            storeIo.Key == "antiga",
            io.Status?.ToString() ?? "sem status");

        File.WriteAllText(xml, XmlComChave("http://seerr:5055", "chave-legada"));
        File.WriteAllText(xml + ".bak", XmlComChave("http://backup:5055", "chave-legada"));
        MediaBarController controllerClear = CriarController(store);
        (int? Status, SeerrSecretsResponse? Body) clear = LerResposta(
            controllerClear.SetSecrets(new SeerrSecretsRequest { ClearSeerrApiKey = true }));
        Check("clear Secrets apaga a chave e limpa o xml",
            clear.Status == StatusCodes.Status200OK &&
            clear.Body?.HasSeerrApiKey == false &&
            store.Key is null &&
            !File.ReadAllText(xml).Contains("chave-legada", StringComparison.Ordinal) &&
            !File.ReadAllText(xml + ".bak").Contains("chave-legada", StringComparison.Ordinal),
            $"{clear.Status} / {store.Key ?? "null"}");

        var storeAmbiguo = new FakeSeerrApiKeyStore("antiga");
        MediaBarController controllerAmbiguo = CriarController(storeAmbiguo);
        (int? Status, SeerrSecretsResponse? Body) ambiguo = LerResposta(
            controllerAmbiguo.SetSecrets(new SeerrSecretsRequest
            {
                ClearSeerrApiKey = true,
                SeerrApiKey = "outra",
            }));
        Check("clear Secrets com chave real devolve 400",
            ambiguo.Status == StatusCodes.Status400BadRequest &&
            storeAmbiguo.Key == "antiga",
            ambiguo.Status?.ToString() ?? "sem status");
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}

{
    string pasta = CriarPastaDeTeste("mediabar-segredo-rotas-falhas");
    try
    {
        (IApplicationPaths paths, FakeApplicationPaths state) = CriarPaths(pasta);
        string xml = Path.Combine(
            state.PluginConfigurationsPath!,
            "Jellyfin.Plugin.MediaBarPlus.xml");
        (IXmlSerializer serializer, _) = CriarXmlSerializer(null);
        IPluginManager manager = DispatchProxy.Create<IPluginManager, FakePluginManager>();

        var storeLimpo = new FakeSeerrApiKeyStore("chave");
        _ = CriarPlugin(paths, serializer, manager, storeLimpo);
        File.WriteAllText(xml, "<?xml version=\"1.0\"?>");
        File.WriteAllText(xml + ".bak", "<?xml version=\"1.0\"?>");
        MediaBarController controllerCorrompido = CriarController(storeLimpo);
        (int? Status, SeerrSecretsResponse? Body) corrompido = LerResposta(
            controllerCorrompido.SetSecrets(new SeerrSecretsRequest { ClearSeerrApiKey = true }));
        Check("clear Secrets com xml corrompido devolve 500 e mantem a chave",
            corrompido.Status == StatusCodes.Status500InternalServerError &&
            storeLimpo.Key == "chave" &&
            File.ReadAllText(xml) == "<?xml version=\"1.0\"?>",
            $"{corrompido.Status} / {storeLimpo.Key ?? "null"}");

        File.WriteAllText(xml, XmlComChave("http://seerr:5055", "chave-legada"));
        File.WriteAllText(xml + ".bak", XmlComChave("http://backup:5055", "chave-legada"));
        var storeFalhaClear = new FakeSeerrApiKeyStore("chave") { FailClear = true };
        MediaBarController controllerFalhaClear = CriarController(storeFalhaClear);
        (int? Status, SeerrSecretsResponse? Body) falhaClear = LerResposta(
            controllerFalhaClear.SetSecrets(new SeerrSecretsRequest { ClearSeerrApiKey = true }));
        Check("clear Secrets com falha ao apagar devolve 500 e limpa o xml",
            falhaClear.Status == StatusCodes.Status500InternalServerError &&
            storeFalhaClear.Key == "chave" &&
            !File.ReadAllText(xml).Contains("chave-legada", StringComparison.Ordinal) &&
            !File.ReadAllText(xml + ".bak").Contains("chave-legada", StringComparison.Ordinal),
            $"{falhaClear.Status} / {storeFalhaClear.Key ?? "null"}");

        var storeNovo = new FakeSeerrApiKeyStore();
        _ = CriarPlugin(paths, serializer, manager, storeNovo);
        File.WriteAllText(xml, "<?xml version=\"1.0\"?>");
        MediaBarController controllerNovo = CriarController(storeNovo);
        (int? Status, SeerrSecretsResponse? Body) novoCorrompido = LerResposta(
            controllerNovo.SetSecrets(new SeerrSecretsRequest { SeerrApiKey = "chave-nova" }));
        Check("POST Secrets com xml corrompido avisa e mantem a chave nova",
            novoCorrompido.Status == StatusCodes.Status500InternalServerError &&
            storeNovo.Key == "chave-nova" &&
            File.ReadAllText(xml) == "<?xml version=\"1.0\"?>",
            $"{novoCorrompido.Status} / {storeNovo.Key ?? "null"}");
    }
    finally
    {
        Directory.Delete(pasta, true);
    }
}

// --- 3.3.0.0: logos que faltam, cache e configuracao ---

DateTimeOffset logoAgora = DateTimeOffset.UtcNow;

Check("cache com data futura nao e fresco",
    !TrendingCachePolicy.IsFresh(logoAgora.AddHours(1), logoAgora));
Check("cache com data futura nao e usavel",
    !TrendingCachePolicy.IsUsable(
        logoAgora.AddHours(1), logoAgora, "hash", "hash"));
Check("cache de uma hora atras e fresco",
    TrendingCachePolicy.IsFresh(logoAgora.AddHours(-1), logoAgora));

const string xmlAntigo33 = """
    <?xml version="1.0" encoding="utf-8"?>
    <PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
      <Enabled>Enabled</Enabled>
      <TrendingUrl>http://seerr:5055</TrendingUrl>
      <TrendingEnabled>true</TrendingEnabled>
      <WebConfig>
        <SyncPageBackdrop>true</SyncPageBackdrop>
      </WebConfig>
    </PluginConfiguration>
    """;

using (var leitorAntigo = new StringReader(xmlAntigo33))
{
    var configAntiga = (PluginConfiguration)new XmlSerializer(
        typeof(PluginConfiguration)).Deserialize(leitorAntigo)!;
    Check("config 3.2 sem FetchMissingLogos liga por padrao",
        configAntiga.FetchMissingLogos);
    Check("config 3.2 preserva SyncPageBackdrop",
        configAntiga.WebConfig.SyncPageBackdrop);
    Check("config 3.3 sem layout usa padroes",
        configAntiga.WebConfig.LayoutDesktop == "marquee" &&
        configAntiga.WebConfig.LayoutMobile == "marquee" &&
        configAntiga.WebConfig.AllowUserLayout,
        $"{configAntiga.WebConfig.LayoutDesktop}/{configAntiga.WebConfig.LayoutMobile}/{configAntiga.WebConfig.AllowUserLayout}");
}

ILibraryManager logoLibrary = DispatchProxy.Create<ILibraryManager, FakeLibraryManager>();
var logoLibraryState = (FakeLibraryManager)(object)logoLibrary;
IProviderManager logoProvider = DispatchProxy.Create<IProviderManager, FakeProviderManager>();
var logoProviderState = (FakeProviderManager)(object)logoProvider;
IDirectoryService logoDirectories = DispatchProxy.Create<IDirectoryService, FakeDirectoryService>();
var logoService = new JellyfinTrendingLogoService(
    logoLibrary,
    logoProvider,
    logoDirectories);

// GetPreferredMetadataLanguage usa os estáticos do BaseItem; os dublês
// respondem como uma biblioteca em pt-BR. Restaurado no fim da seção.
ILibraryManager? libraryManagerAnterior = BaseItem.LibraryManager;
BaseItem.LibraryManager = logoLibrary;
logoLibraryState.LibraryOptions.PreferredMetadataLanguage = "pt-BR";
logoLibraryState.LibraryOptions.MetadataCountryCode = "BR";

var filmeSemLogo = new Movie
{
    Id = Guid.NewGuid(),
    Path = "/media/filmes/sem-logo",
};
logoLibraryState.ExistingItem = filmeSemLogo;
Check("HasLogo sem logo", !logoService.HasLogo(filmeSemLogo.Id.ToString("D")));
Check("HasLogo id invalido", !logoService.HasLogo("nao-e-guid"));
logoLibraryState.ExistingItem = null;
Check("HasLogo item ausente",
    !logoService.HasLogo(Guid.NewGuid().ToString("D")));

var filmeComLogo = new Movie
{
    Id = Guid.NewGuid(),
    Path = "/media/filmes/com-logo",
};
filmeComLogo.SetImage(
    new ItemImageInfo
    {
        Path = "/media/filmes/com-logo/logo.png",
        Type = ImageType.Logo,
    },
    0);
logoLibraryState.ExistingItem = filmeComLogo;
Check("HasLogo com logo",
    logoService.HasLogo(filmeComLogo.Id.ToString("D")));

var filmeRefresh = new Movie
{
    Id = Guid.NewGuid(),
    Path = "/media/filmes/refresh",
};
logoLibraryState.ExistingItem = filmeRefresh;
logoProviderState.QueueRefreshes.Clear();
LogoRequestOutcome resultadoFilme = await logoService.RequestLogoAsync(
    filmeRefresh.Id,
    CancellationToken.None);
FakeProviderManager.QueueCall pedidoFilme =
    logoProviderState.QueueRefreshes.Single();
Check("filme pede logo como tentativa",
    resultadoFilme == LogoRequestOutcome.Attempted);
Check("refresh mantem metadados",
    pedidoFilme.Options.MetadataRefreshMode == MetadataRefreshMode.None);
Check("refresh so imagens",
    pedidoFilme.Options.ImageRefreshMode == MetadataRefreshMode.FullRefresh);
Check("refresh nunca substitui todas",
    !pedidoFilme.Options.ReplaceAllImages);
Check("refresh sem tipos a substituir",
    pedidoFilme.Options.ReplaceImages.Count == 0);
Check("refresh preso ao caminho do item",
    pedidoFilme.Options.RefreshPaths.Contains(filmeRefresh.Path));
Check("refresh com prioridade baixa",
    pedidoFilme.Priority == RefreshPriority.Low);
Check("refresh com o id do item",
    pedidoFilme.ItemId == filmeRefresh.Id);

var serie = new RecordingSeries
{
    Id = Guid.NewGuid(),
    Path = "/media/series/teste",
    PreferredMetadataLanguage = "pt",
};
serie.SetImage(
    new ItemImageInfo
    {
        Path = "/media/series/teste/poster.jpg",
        Type = ImageType.Primary,
    },
    0);
logoLibraryState.ExistingItem = serie;
logoProviderState.RemoteImages = new[]
{
    new RemoteImageInfo
    {
        Url = "http://img/logo-en.png",
        Width = 1000,
        Language = "en",
    },
    new RemoteImageInfo
    {
        Url = "http://img/logo-pt.png",
        Width = 200,
        Language = "pt",
    },
};
logoProviderState.QueueRefreshes.Clear();
logoProviderState.RemoteImageQueries.Clear();
logoProviderState.SavedImages.Clear();
LogoRequestOutcome resultadoSerie = await logoService.RequestLogoAsync(
    serie.Id,
    CancellationToken.None);
Check("serie consulta apenas logo",
    logoProviderState.RemoteImageQueries.Count == 1 &&
    logoProviderState.RemoteImageQueries[0].Query.ImageType == ImageType.Logo);
Check("serie consulta todos os idiomas",
    logoProviderState.RemoteImageQueries[0].Query.IncludeAllLanguages);
Check("serie escolhe o idioma do item",
    logoProviderState.SavedImages.Single().Url == "http://img/logo-pt.png");
Check("serie persiste a imagem", serie.ImageUpdates == 1);
Check("serie nao enfileira refresh",
    logoProviderState.QueueRefreshes.Count == 0);
Check("serie devolve tentativa",
    resultadoSerie == LogoRequestOutcome.Attempted);

var serieSemLogo = new RecordingSeries
{
    Id = Guid.NewGuid(),
    Path = "/media/series/sem-logo",
};
logoLibraryState.ExistingItem = serieSemLogo;
logoProviderState.RemoteImages = Array.Empty<RemoteImageInfo>();
logoProviderState.SavedImages.Clear();
LogoRequestOutcome serieSemResultado = await logoService.RequestLogoAsync(
    serieSemLogo.Id,
    CancellationToken.None);
Check("serie sem fonte conta como tentativa",
    serieSemResultado == LogoRequestOutcome.Attempted &&
    logoProviderState.SavedImages.Count == 0 &&
    serieSemLogo.ImageUpdates == 0);

var filmeBloqueado = new Movie
{
    Id = Guid.NewGuid(),
    Path = "/media/filmes/bloqueado",
    IsLocked = true,
};
logoLibraryState.ExistingItem = filmeBloqueado;
logoProviderState.QueueRefreshes.Clear();
LogoRequestOutcome resultadoBloqueado = await logoService.RequestLogoAsync(
    filmeBloqueado.Id,
    CancellationToken.None);
Check("item bloqueado nao pede",
    resultadoBloqueado == LogoRequestOutcome.Skipped &&
    logoProviderState.QueueRefreshes.Count == 0);

logoLibraryState.ExistingItem = null;
LogoRequestOutcome resultadoAusente = await logoService.RequestLogoAsync(
    Guid.NewGuid(),
    CancellationToken.None);
Check("item ausente nao pede",
    resultadoAusente == LogoRequestOutcome.Skipped);

var filmeComFalha = new Movie
{
    Id = Guid.NewGuid(),
    Path = "/media/filmes/falha",
};
logoLibraryState.ExistingItem = filmeComFalha;
logoProviderState.ThrowQueueRefresh = true;
LogoRequestOutcome resultadoFalha = await logoService.RequestLogoAsync(
    filmeComFalha.Id,
    CancellationToken.None);
logoProviderState.ThrowQueueRefresh = false;
Check("falha no pedido vira Failed",
    resultadoFalha == LogoRequestOutcome.Failed);

// --- 3.4.1.0: idioma efetivo e ordem dos logos ---

try
{
    RemoteImageInfo Imagem(
        string url,
        string? idioma = null,
        double? nota = null,
        int? largura = null) => new RemoteImageInfo
        {
            Url = url,
            Language = idioma,
            CommunityRating = nota,
            Width = largura,
        };

    RecordingSeries NovaSerie(string caminho) => new RecordingSeries
    {
        Id = Guid.NewGuid(),
        Path = caminho,
    };

    async Task<string?> Escolher(
        RecordingSeries item,
        params RemoteImageInfo[] imagens)
    {
        logoLibraryState.ExistingItem = item;
        logoProviderState.RemoteImages = imagens;
        logoProviderState.SavedImages.Clear();
        logoProviderState.RemoteImageQueries.Clear();
        logoProviderState.QueueRefreshes.Clear();
        LogoRequestOutcome resultado = await logoService.RequestLogoAsync(
            item.Id,
            CancellationToken.None);
        Check(
            "pedido de logo tentado",
            resultado == LogoRequestOutcome.Attempted,
            resultado.ToString());
        return logoProviderState.SavedImages.Count == 1
            ? logoProviderState.SavedImages[0].Url
            : null;
    }

    string? escolhidoPt = await Escolher(
        NovaSerie("/media/series/pt"),
        Imagem("http://img/ar.png", "ar", 9, 2000),
        Imagem("http://img/en.png", "en", 9, 2000),
        Imagem("http://img/sem-idioma.png", null, 9, 2000),
        Imagem("http://img/pt.png", "pt", 4, 100));
    Check(
        "pt-BR efetivo escolhe pt",
        escolhidoPt == "http://img/pt.png",
        escolhidoPt ?? "null");

    string? escolhidoSemIdioma = await Escolher(
        NovaSerie("/media/series/sem-idioma"),
        Imagem("http://img/ar.png", "ar", 9, 2000),
        Imagem("http://img/en.png", "en", 9, 2000),
        Imagem("http://img/sem-idioma.png", null, 4, 100));
    Check(
        "sem pt escolhe sem idioma",
        escolhidoSemIdioma == "http://img/sem-idioma.png",
        escolhidoSemIdioma ?? "null");

    string? escolhidoEn = await Escolher(
        NovaSerie("/media/series/en"),
        Imagem("http://img/ar.png", "ar", 9, 2000),
        Imagem("http://img/en.png", "en", 4, 100));
    Check(
        "sem pt e sem idioma escolhe en",
        escolhidoEn == "http://img/en.png",
        escolhidoEn ?? "null");

    string? escolhidoAr = await Escolher(
        NovaSerie("/media/series/ar"),
        Imagem("http://img/ar.png", "ar", 4, 100));
    Check(
        "so ar escolhe ar",
        escolhidoAr == "http://img/ar.png",
        escolhidoAr ?? "null");

    var serieEspanhol = NovaSerie("/media/series/es");
    serieEspanhol.PreferredMetadataLanguage = "es";
    string? escolhidoEs = await Escolher(
        serieEspanhol,
        Imagem("http://img/pt.png", "pt", 9, 2000),
        Imagem("http://img/es.png", "es", 4, 100));
    Check(
        "sobrescrita do item vence a biblioteca",
        escolhidoEs == "http://img/es.png",
        escolhidoEs ?? "null");

    string? escolhidoNota = await Escolher(
        NovaSerie("/media/series/nota"),
        Imagem("http://img/pt-larga.png", "pt", 5, 2000),
        Imagem("http://img/pt-nota.png", "pt", 8, 100));
    Check(
        "nota vence largura",
        escolhidoNota == "http://img/pt-nota.png",
        escolhidoNota ?? "null");

    string? escolhidoLargura = await Escolher(
        NovaSerie("/media/series/largura"),
        Imagem("http://img/pt-200.png", "pt", 8, 200),
        Imagem("http://img/pt-300.png", "pt", 8, 300));
    Check(
        "largura desempata a nota",
        escolhidoLargura == "http://img/pt-300.png",
        escolhidoLargura ?? "null");

    string? escolhidoUrl = await Escolher(
        NovaSerie("/media/series/url"),
        Imagem("http://img/z.png", "pt", 8, 300),
        Imagem("http://img/a.png", "pt", 8, 300));
    Check(
        "url desempata em ordem estavel",
        escolhidoUrl == "http://img/a.png",
        escolhidoUrl ?? "null");

    var filmeLogoRemoto = new RecordingMovie
    {
        Id = Guid.NewGuid(),
        Path = "/media/filmes/logo-remoto",
    };
    logoLibraryState.ExistingItem = filmeLogoRemoto;
    logoProviderState.RemoteImages = new[]
    {
        Imagem("http://img/filme-en.png", "en", 9, 2000),
        Imagem("http://img/filme-pt.png", "pt", 4, 100),
    };
    logoProviderState.SavedImages.Clear();
    logoProviderState.QueueRefreshes.Clear();
    LogoRequestOutcome filmeRemotoResultado =
        await logoService.RequestLogoAsync(
            filmeLogoRemoto.Id,
            CancellationToken.None);
    Check(
        "filme com logo remoto grava a escolhida",
        filmeRemotoResultado == LogoRequestOutcome.Attempted &&
        logoProviderState.SavedImages.Count == 1 &&
        logoProviderState.SavedImages[0].Url == "http://img/filme-pt.png",
        logoProviderState.SavedImages.Count == 1
            ? logoProviderState.SavedImages[0].Url
            : "sem imagem");
    Check(
        "filme com logo remoto persiste",
        filmeLogoRemoto.ImageUpdates == 1,
        filmeLogoRemoto.ImageUpdates.ToString(CultureInfo.InvariantCulture));
    Check(
        "filme com logo remoto nao enfileira refresh",
        logoProviderState.QueueRefreshes.Count == 0,
        logoProviderState.QueueRefreshes.Count.ToString(CultureInfo.InvariantCulture));

    var filmeSemLogoRemoto = new RecordingMovie
    {
        Id = Guid.NewGuid(),
        Path = "/media/filmes/sem-logo-remoto",
    };
    logoLibraryState.ExistingItem = filmeSemLogoRemoto;
    logoProviderState.RemoteImages = Array.Empty<RemoteImageInfo>();
    logoProviderState.SavedImages.Clear();
    logoProviderState.QueueRefreshes.Clear();
    LogoRequestOutcome filmeSemRemotoResultado =
        await logoService.RequestLogoAsync(
            filmeSemLogoRemoto.Id,
            CancellationToken.None);
    Check(
        "filme sem logo remoto mantem o refresh",
        filmeSemRemotoResultado == LogoRequestOutcome.Attempted &&
        logoProviderState.SavedImages.Count == 0 &&
        logoProviderState.QueueRefreshes.Count == 1 &&
        filmeSemLogoRemoto.ImageUpdates == 0,
        $"{logoProviderState.QueueRefreshes.Count}/{filmeSemLogoRemoto.ImageUpdates}");

    var serieSemRemoto = new RecordingSeries
    {
        Id = Guid.NewGuid(),
        Path = "/media/series/sem-logo-remoto",
    };
    logoLibraryState.ExistingItem = serieSemRemoto;
    logoProviderState.RemoteImages = Array.Empty<RemoteImageInfo>();
    logoProviderState.SavedImages.Clear();
    logoProviderState.QueueRefreshes.Clear();
    LogoRequestOutcome serieSemRemotoResultado =
        await logoService.RequestLogoAsync(
            serieSemRemoto.Id,
            CancellationToken.None);
    Check(
        "serie sem logo remoto nao enfileira refresh",
        serieSemRemotoResultado == LogoRequestOutcome.Attempted &&
        logoProviderState.SavedImages.Count == 0 &&
        logoProviderState.QueueRefreshes.Count == 0,
        $"{logoProviderState.QueueRefreshes.Count}");

    var serieCorrida = new RecordingSeries
    {
        Id = Guid.NewGuid(),
        Path = "/media/series/corrida",
    };
    logoLibraryState.ExistingItem = serieCorrida;
    logoProviderState.RemoteImages = new[]
    {
        Imagem("http://img/pt.png", "pt", 8, 300),
    };
    logoProviderState.SavedImages.Clear();
    logoProviderState.QueueRefreshes.Clear();
    logoProviderState.AfterRemoteImages = () => serieCorrida.SetImage(
        new ItemImageInfo
        {
            Path = "/media/series/corrida/logo.png",
            Type = ImageType.Logo,
        },
        0);
    LogoRequestOutcome corridaResultado =
        await logoService.RequestLogoAsync(
            serieCorrida.Id,
            CancellationToken.None);
    logoProviderState.AfterRemoteImages = null;
    Check(
        "logo que aparece antes da gravacao vira Skipped",
        corridaResultado == LogoRequestOutcome.Skipped &&
        logoProviderState.SavedImages.Count == 0 &&
        serieCorrida.ImageUpdates == 0,
        corridaResultado.ToString());

    logoLibraryState.ExistingItem = filmeComLogo;
    logoProviderState.RemoteImageQueries.Clear();
    logoProviderState.QueueRefreshes.Clear();
    LogoRequestOutcome jaTemResultado =
        await logoService.RequestLogoAsync(
            filmeComLogo.Id,
            CancellationToken.None);
    Check(
        "logo existente nao consulta nem sobrescreve",
        jaTemResultado == LogoRequestOutcome.Skipped &&
        logoProviderState.RemoteImageQueries.Count == 0 &&
        logoProviderState.QueueRefreshes.Count == 0,
        jaTemResultado.ToString());
}
finally
{
    BaseItem.LibraryManager = libraryManagerAnterior;
    logoLibraryState.LibraryOptions.PreferredMetadataLanguage = string.Empty;
    logoLibraryState.LibraryOptions.MetadataCountryCode = string.Empty;
}

var cenarioLogos = new CenarioLogos();
Guid[] idsLogos = Enumerable.Range(1, 5)
    .Select(_ => Guid.NewGuid())
    .ToArray();
for (int i = 0; i < idsLogos.Length; i++)
{
    cenarioLogos.Add(100 + i, idsLogos[i], hasLogo: i < 3);
}

TrendingRefreshResult resultadoLogos = await cenarioLogos.Service.RefreshAsync(
    true,
    CancellationToken.None);
Check("refresh conta os itens com logo", resultadoLogos.WithLogo == 3,
    resultadoLogos.WithLogo?.ToString() ?? "null");
Check("refresh pede so os sem logo",
    cenarioLogos.Logos.Requests.Count == 2 &&
    cenarioLogos.Logos.Requests.All(id => idsLogos.Skip(3).Contains(id)),
    string.Join(",", cenarioLogos.Logos.Requests));
Check("cache guarda a data so dos pedidos",
    cenarioLogos.Store.Cache!.Items.Count(item =>
        item.LogoAttemptedAt is not null) == 2);
Check("log unico com as contagens",
    cenarioLogos.Logger.Messages.Count == 1 &&
    cenarioLogos.Logger.Messages[0] ==
        "MediaBar trending: 5 candidates, 5 matched, 3 with logo, 2 logo requests, 0 skipped, 0 failed.",
    string.Join(" | ", cenarioLogos.Logger.Messages));
Check("log sem ids nem segredo",
    cenarioLogos.Logger.Messages.All(message =>
        !message.Contains(idsLogos[0].ToString("D"), StringComparison.Ordinal) &&
        !message.Contains("chave-logos", StringComparison.Ordinal) &&
        !message.Contains("http://", StringComparison.Ordinal)));

var cenarioGate = new CenarioLogos(new FixedTimeProvider(logoAgora));
Guid[] idsGate = Enumerable.Range(1, 5)
    .Select(_ => Guid.NewGuid())
    .ToArray();
for (int i = 0; i < idsGate.Length; i++)
{
    cenarioGate.Add(200 + i, idsGate[i], hasLogo: false);
}

cenarioGate.Store.Cache = new TrendingCache
{
    SourceHash = cenarioGate.Hash,
    UpdatedAt = logoAgora.AddHours(-1),
    Items = new List<TrendingItem>
    {
        new() { MediaType = "movie", TmdbId = 200, ItemId = idsGate[0].ToString("D") },
        new() { MediaType = "movie", TmdbId = 201, ItemId = idsGate[1].ToString("D"), LogoAttemptedAt = logoAgora.AddDays(-6) },
        new() { MediaType = "movie", TmdbId = 202, ItemId = idsGate[2].ToString("D"), LogoAttemptedAt = logoAgora.AddDays(-7) },
        new() { MediaType = "movie", TmdbId = 203, ItemId = idsGate[3].ToString("D"), LogoAttemptedAt = logoAgora.AddDays(-8) },
        new() { MediaType = "movie", TmdbId = 204, ItemId = idsGate[4].ToString("D"), LogoAttemptedAt = logoAgora.AddHours(1) },
    },
};
TrendingRefreshResult resultadoGate = await cenarioGate.Service.RefreshAsync(
    true,
    CancellationToken.None);
Check("7 dias e o limite: 6 nao pede, 7 pede",
    cenarioGate.Logos.Requests.Count == 4 &&
    !cenarioGate.Logos.Requests.Contains(idsGate[1]) &&
    cenarioGate.Logos.Requests.Contains(idsGate[2]),
    string.Join(",", cenarioGate.Logos.Requests));
Check("data futura pede de novo",
    cenarioGate.Logos.Requests.Contains(idsGate[4]));
Check("data nula pede",
    cenarioGate.Logos.Requests.Contains(idsGate[0]));
Check("data de 8 dias pede",
    cenarioGate.Logos.Requests.Contains(idsGate[3]));

var cenarioDesligado = new CenarioLogos();
cenarioDesligado.Config.FetchMissingLogos = false;
Guid idDesligado = Guid.NewGuid();
cenarioDesligado.Add(300, idDesligado, hasLogo: false);
TrendingRefreshResult resultadoDesligado = await cenarioDesligado.Service.RefreshAsync(
    true,
    CancellationToken.None);
Check("opcao desligada nao pede logo",
    cenarioDesligado.Logos.Requests.Count == 0);
Check("opcao desligada ainda conta com logo",
    resultadoDesligado.WithLogo == 0);

var cenarioEmAltaDesligado = new CenarioLogos();
cenarioEmAltaDesligado.Config.TrendingEnabled = false;
Guid idEmAltaDesligado = Guid.NewGuid();
cenarioEmAltaDesligado.Add(301, idEmAltaDesligado, hasLogo: true);
cenarioEmAltaDesligado.Add(302, Guid.NewGuid(), hasLogo: false);
TrendingRefreshResult resultadoEmAltaDesligado =
    await cenarioEmAltaDesligado.Service.RefreshAsync(
        true,
        CancellationToken.None);
Check("trending desligado no teste nao pede logo",
    cenarioEmAltaDesligado.Logos.Requests.Count == 0);
Check("trending desligado no teste conta com logo",
    resultadoEmAltaDesligado.WithLogo == 1);

var cenarioPreserva = new CenarioLogos();
Guid idPreserva = Guid.NewGuid();
cenarioPreserva.Add(500, idPreserva, hasLogo: false);
cenarioPreserva.Store.Cache = new TrendingCache
{
    SourceHash = cenarioPreserva.Hash,
    UpdatedAt = logoAgora.AddHours(-1),
    Items = new List<TrendingItem>
    {
        new()
        {
            MediaType = "movie",
            TmdbId = 500,
            ItemId = "id-que-mudou",
            LogoAttemptedAt = logoAgora.AddDays(-1),
        },
    },
};
TrendingRefreshResult resultadoPreserva =
    await cenarioPreserva.Service.RefreshAsync(
        true,
        CancellationToken.None);
TrendingItem? itemPreservado = cenarioPreserva.Store.Cache!.Items
    .SingleOrDefault(item => item.TmdbId == 500);
Check("data preservada por tipo e tmdb com id novo",
    cenarioPreserva.Logos.Requests.Count == 0 &&
    itemPreservado?.ItemId == idPreserva.ToString("D") &&
    itemPreservado?.LogoAttemptedAt is not null);

var cenarioFalhaLogo = new CenarioLogos();
Guid idFalhaLogo = Guid.NewGuid();
cenarioFalhaLogo.Add(600, idFalhaLogo, hasLogo: false);
cenarioFalhaLogo.Logos.FailFor.Add(idFalhaLogo);
TrendingRefreshResult resultadoFalhaLogo =
    await cenarioFalhaLogo.Service.RefreshAsync(
        true,
        CancellationToken.None);
TrendingItem? itemFalhaLogo = cenarioFalhaLogo.Store.Cache!.Items
    .SingleOrDefault(item => item.TmdbId == 600);
Check("pedido com falha nao marca a data",
    itemFalhaLogo?.LogoAttemptedAt is null);
Check("pedido com falha nao derruba o refresh",
    resultadoFalhaLogo.Reachable && resultadoFalhaLogo.WithLogo == 0);

var cenarioCopia = new CenarioLogos();
Guid idCopiaAntigo = Guid.NewGuid();
Guid idCopiaNovo = Guid.NewGuid();
cenarioCopia.Store.Cache = new TrendingCache
{
    SourceHash = cenarioCopia.Hash,
    UpdatedAt = logoAgora.AddHours(-1),
    Items = new List<TrendingItem>
    {
        new()
        {
            MediaType = "movie",
            TmdbId = 700,
            ItemId = idCopiaAntigo.ToString("D"),
            LogoAttemptedAt = logoAgora.AddDays(-2),
        },
    },
};
cenarioCopia.Lookup.RenamedItemIds[idCopiaAntigo.ToString("D")] =
    idCopiaNovo.ToString("D");
TrendingResponse respostaCopia = cenarioCopia.Service.GetCurrent(Guid.NewGuid());
TrendingItem? itemCopia = cenarioCopia.Store.Cache!.Items.Single();
Check("GetCurrent renomeia o item",
    respostaCopia.Items.SequenceEqual(new[] { idCopiaNovo.ToString("D") }));
Check("GetCurrent preserva a data no cache novo",
    itemCopia.ItemId == idCopiaNovo.ToString("D") &&
    itemCopia.LogoAttemptedAt is not null);

var cenarioCacheNulo = new CenarioLogos();
cenarioCacheNulo.Add(800, Guid.NewGuid(), hasLogo: false);
cenarioCacheNulo.Store.Cache = new TrendingCache
{
    Items = new List<TrendingItem> { null! },
};
TrendingRefreshResult resultadoCacheNulo =
    await cenarioCacheNulo.Service.RefreshAsync(
        true,
        CancellationToken.None);
Check("cache com item nulo nao quebra",
    resultadoCacheNulo.Reachable &&
    cenarioCacheNulo.Logos.Requests.Count == 1);

var configSemLogos = new PluginConfiguration
{
    TrendingEnabled = true,
    TrendingUrl = "http://seerr:5055",
    TrendingWindow = "week",
    TrendingPages = 2,
};
var segredoSemLogos = new FakeSeerrApiKeyStore("chave-sem-logos");
var lojaSemLogos = new MemoryTrendingCacheStore(new TrendingCache
{
    SourceHash = PluginConfiguration.TrendingSourceHash(
        configSemLogos.TrendingUrl,
        configSemLogos.TrendingWindow,
        configSemLogos.TrendingPages,
        segredoSemLogos.Key!),
    UpdatedAt = logoAgora.AddHours(-1),
    Items = new List<TrendingItem>
    {
        new() { MediaType = "movie", TmdbId = 900, ItemId = Guid.NewGuid().ToString("D") },
    },
});
var servicoSemLogos = new TrendingService(
    new FixedConfigurationProvider(configSemLogos),
    new FakeSeerrClient(),
    new FakeLookup(),
    lojaSemLogos,
    segredoSemLogos,
    NullLogger<TrendingService>.Instance);
TrendingRefreshResult resultadoSemLogos = await servicoSemLogos.RefreshAsync(
    false,
    CancellationToken.None);
Check("cache fresco sem servico nao conta logo",
    resultadoSemLogos.WithLogo is null);

var configChave = new PluginConfiguration
{
    TrendingEnabled = true,
    TrendingUrl = "http://seerr:5055",
    TrendingWindow = "week",
    TrendingPages = 2,
};
var seerrChave = new FakeSeerrClient
{
    Result = new SeerrTrendingFetchResult(),
};
var servicoChave = new TrendingService(
    new FixedConfigurationProvider(configChave),
    seerrChave,
    new FakeLookup(),
    new MemoryTrendingCacheStore(),
    new FakeSeerrApiKeyStore("chave-3.2"),
    NullLogger<TrendingService>.Instance);
await servicoChave.RefreshAsync(true, CancellationToken.None);
Check("config 3.2 usa a chave do arquivo proprio",
    seerrChave.LastApiKey == "chave-3.2",
    seerrChave.LastApiKey ?? "null");

Console.WriteLine(failures == 0 ? "TODOS OS TESTES PASSARAM" : $"{failures} FALHARAM");
return failures == 0 ? 0 : 1;

static ActionResult CallGetFile(string? ifNoneMatch, out string etag)
{
    var controller = new MediaBarController
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
    };

    if (ifNoneMatch is not null)
    {
        controller.Request.Headers.IfNoneMatch = ifNoneMatch;
    }

    ActionResult result = controller.GetFile("slideshowpure.js");
    etag = controller.Response.Headers.ETag.ToString();
    return result;
}

static bool IsNotModified(ActionResult result) =>
    result is StatusCodeResult status && status.StatusCode == StatusCodes.Status304NotModified;

static int GetFreePort()
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    return port;
}

static int Count(string text, string needle)
{
    int count = 0;
    int index = 0;
    while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
    {
        count++;
        index += needle.Length;
    }

    return count;
}

static bool Lancou<T>(Action action)
    where T : Exception
{
    try
    {
        action();
        return false;
    }
    catch (T)
    {
        return true;
    }
    catch
    {
        return false;
    }
}

static MediaBarController CriarController(ISeerrApiKeyStore? secrets)
{
    return new MediaBarController(null, null, null, secrets)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
    };
}

static (int? Status, SeerrSecretsResponse? Body) LerResposta(
    ActionResult<SeerrSecretsResponse> result)
{
    if (result.Result is OkObjectResult ok && ok.Value is SeerrSecretsResponse body)
    {
        return (StatusCodes.Status200OK, body);
    }

    if (result.Result is ObjectResult objectResult)
    {
        return (objectResult.StatusCode, objectResult.Value as SeerrSecretsResponse);
    }

    if (result.Result is StatusCodeResult status)
    {
        return (status.StatusCode, null);
    }

    return (null, null);
}

// --- Atualizacao 3.1.0.0 -> 3.1.1.0 ---

static string CriarPastaDeTeste(string nome)
{
    string pasta = Path.Combine(Path.GetTempPath(), $"{nome}-{Guid.NewGuid():N}");
    Directory.CreateDirectory(pasta);
    return pasta;
}

static (IApplicationPaths Paths, FakeApplicationPaths State) CriarPaths(string pasta)
{
    IApplicationPaths paths = DispatchProxy.Create<IApplicationPaths, FakeApplicationPaths>();
    var state = (FakeApplicationPaths)(object)paths;
    string plugins = Path.Combine(pasta, "plugins");
    string config = Path.Combine(pasta, "config");
    string data = Path.Combine(pasta, "data");
    state.PluginsPath = plugins;
    state.PluginConfigurationsPath = config;
    state.DataPath = data;
    Directory.CreateDirectory(plugins);
    Directory.CreateDirectory(config);
    Directory.CreateDirectory(data);
    return (paths, state);
}

static (IXmlSerializer Serializer, FakeXmlSerializer State) CriarXmlSerializer(object? resultado)
{
    IXmlSerializer serializer = DispatchProxy.Create<IXmlSerializer, FakeXmlSerializer>();
    var state = (FakeXmlSerializer)(object)serializer;
    state.DeserializeResult = resultado;
    return (serializer, state);
}

static MediaBarPlugin CriarPlugin(
    IApplicationPaths paths,
    IXmlSerializer serializer,
    IPluginManager manager,
    ISeerrApiKeyStore? secrets = null,
    ILogger<MediaBarPlugin>? logger = null)
{
    var services = new ServiceCollection();
    services.AddSingleton(manager);
    if (secrets is not null)
    {
        services.AddSingleton(secrets);
    }

    if (logger is not null)
    {
        services.AddSingleton(logger);
    }

    return new MediaBarPlugin(paths, serializer, services.BuildServiceProvider());
}

static string XmlDeConfiguracao(string trendingUrl, MediaBarState enabled = MediaBarState.Enabled)
{
    return $"""
        <?xml version="1.0" encoding="utf-8"?>
        <PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
          <Enabled>{enabled}</Enabled>
          <TrendingUrl>{trendingUrl}</TrendingUrl>
          <TrendingEnabled>true</TrendingEnabled>
        </PluginConfiguration>
        """;
}

static string XmlComChave(string trendingUrl, string chave)
{
    return $"""
        <?xml version="1.0" encoding="utf-8"?>
        <PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
          <Enabled>Enabled</Enabled>
          <TrendingUrl>{trendingUrl}</TrendingUrl>
          <TrendingEnabled>true</TrendingEnabled>
          <TrendingApiKey>{chave}</TrendingApiKey>
        </PluginConfiguration>
        """;
}

static LocalPlugin CriarEntrada(
    string pasta,
    Guid id,
    string versao,
    string nome,
    IPlugin? instancia = null)
{
    var entrada = new LocalPlugin(pasta, true, new PluginManifest
    {
        Id = id,
        Name = nome,
        Version = versao,
        Status = PluginStatus.Active,
    });
    entrada.Instance = instancia;
    return entrada;
}

sealed class FakeHttpClientFactory : IHttpClientFactory
{
    private readonly HttpMessageHandler _handler;

    public FakeHttpClientFactory(HttpMessageHandler handler)
    {
        _handler = handler;
    }

    public HttpClient CreateClient(string name) => new HttpClient(_handler, disposeHandler: false);
}

sealed class SequenceHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<HttpResponseMessage> _responses;

    public SequenceHttpMessageHandler(params HttpResponseMessage[] responses)
    {
        _responses = new Queue<HttpResponseMessage>(responses);
    }

    public List<(string Uri, string? ApiKey)> Requests { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string? apiKey = request.Headers.TryGetValues("X-Api-Key", out IEnumerable<string>? values)
            ? values.FirstOrDefault()
            : null;
        Requests.Add((request.RequestUri?.ToString() ?? string.Empty, apiKey));

        if (_responses.Count == 0)
        {
            throw new InvalidOperationException("sem resposta preparada");
        }

        return Task.FromResult(_responses.Dequeue());
    }
}

sealed class HangingHttpMessageHandler : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        return new HttpResponseMessage(HttpStatusCode.OK);
    }
}

sealed class OversizedHttpContent : HttpContent
{
    public OversizedHttpContent(long length)
    {
        Headers.ContentLength = length;
    }

    protected override Task SerializeToStreamAsync(
        Stream stream,
        TransportContext? context)
    {
        throw new InvalidOperationException("o cliente leu um corpo grande demais");
    }

    protected override bool TryComputeLength(out long length)
    {
        length = Headers.ContentLength ?? 0;
        return true;
    }
}

sealed class StreamingOversizedHttpContent : HttpContent
{
    private readonly LimitlessReadStream _stream;

    public StreamingOversizedHttpContent(long length)
    {
        _stream = new LimitlessReadStream(length);
    }

    public long Remaining => _stream.Remaining;

    protected override Task SerializeToStreamAsync(
        Stream stream,
        TransportContext? context)
    {
        throw new InvalidOperationException("o cliente bufferizou o corpo inteiro");
    }

    protected override Task<Stream> CreateContentReadStreamAsync()
    {
        return Task.FromResult<Stream>(_stream);
    }

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}

sealed class LimitlessReadStream : Stream
{
    private long _remaining;

    public LimitlessReadStream(long length)
    {
        _remaining = length;
    }

    public long Remaining => _remaining;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (_remaining <= 0)
        {
            return 0;
        }

        int size = (int)Math.Min(count, _remaining);
        Array.Clear(buffer, offset, size);
        _remaining -= size;
        return size;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }
}

sealed class FakeSeerrClient : ISeerrClient
{
    public SeerrTrendingFetchResult Result { get; set; } = new SeerrTrendingFetchResult();

    public int Calls { get; private set; }

    public string? LastApiKey { get; private set; }

    public Task<SeerrTrendingFetchResult> FetchTrendingAsync(
        string baseUrl,
        string apiKey,
        string window,
        int pages,
        CancellationToken cancellationToken)
    {
        Calls++;
        LastApiKey = apiKey;
        return Task.FromResult(Result);
    }
}

sealed class FakeSeerrApiKeyStore : ISeerrApiKeyStore
{
    public FakeSeerrApiKeyStore(string? key = null)
    {
        Key = key;
    }

    public string? Key { get; set; }

    public bool Unreadable { get; set; }

    public bool FailSet { get; set; }

    public bool FailClear { get; set; }

    public int SetCalls { get; private set; }

    public SeerrApiKeySnapshot Read()
    {
        if (Unreadable)
        {
            return new SeerrApiKeySnapshot(SeerrApiKeyStatus.Unreadable, null);
        }

        return string.IsNullOrWhiteSpace(Key)
            ? new SeerrApiKeySnapshot(SeerrApiKeyStatus.Absent, null)
            : new SeerrApiKeySnapshot(SeerrApiKeyStatus.Present, Key);
    }

    public void SetKey(string key)
    {
        SetCalls++;
        if (FailSet)
        {
            throw new IOException("falha de teste");
        }

        if (key.Any(char.IsControl) || key.Trim().Length > SeerrApiKeyStore.MaxKeyLength)
        {
            throw new ArgumentException("invalid key", nameof(key));
        }

        Key = key.Trim();
    }

    public void Clear()
    {
        if (FailClear)
        {
            throw new IOException("falha de teste");
        }

        Key = null;
    }
}

sealed class RecordingLogger<T> : ILogger<T>
{
    public List<string> Messages { get; } = new List<string>();

    public IDisposable BeginScope<TState>(TState state)
        where TState : notnull
    {
        return NullScope.Instance;
    }

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Messages.Add(formatter(state, exception));
        if (exception is not null)
        {
            Messages.Add(exception.ToString());
        }
    }

    private sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new NullScope();

        public void Dispose()
        {
        }
    }
}

sealed class FixedConfigurationProvider : ITrendingConfigurationProvider
{
    public FixedConfigurationProvider(PluginConfiguration configuration)
    {
        Current = configuration;
    }

    public PluginConfiguration Current { get; }
}

sealed class MemoryTrendingCacheStore : ITrendingCacheStore
{
    public MemoryTrendingCacheStore(TrendingCache? cache = null)
    {
        Cache = cache;
    }

    public TrendingCache? Cache { get; set; }

    public TrendingCache? Load() => Cache;

    public void Save(TrendingCache cache) => Cache = cache;
}

public class FakeApplicationPaths : DispatchProxy
{
    public string? PluginsPath { get; set; }

    public string? PluginConfigurationsPath { get; set; }

    public string? DataPath { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        if (targetMethod.Name == "get_PluginsPath")
        {
            return PluginsPath;
        }

        if (targetMethod.Name == "get_PluginConfigurationsPath")
        {
            return PluginConfigurationsPath;
        }

        if (targetMethod.Name == "get_DataPath")
        {
            return DataPath;
        }

        if (targetMethod.Name.StartsWith("get_", StringComparison.Ordinal))
        {
            return null;
        }

        throw new NotImplementedException(targetMethod.Name);
    }
}

public class FakeXmlSerializer : DispatchProxy
{
    public object? DeserializeResult { get; set; }

    public int DeserializeCalls { get; private set; }

    public int SerializeCalls { get; private set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        switch (targetMethod.Name)
        {
            case "DeserializeFromFile":
                DeserializeCalls++;
                return DeserializeResult ?? new PluginConfiguration();
            case "SerializeToFile":
                SerializeCalls++;
                return null;
            default:
                throw new NotImplementedException(targetMethod.Name);
        }
    }
}

public class ForeignConfiguration : BasePluginConfiguration
{
}

public class FakePluginManager : DispatchProxy
{
    public Guid? InstalledId { get; set; }

    public List<LocalPlugin> Plugins { get; } = new List<LocalPlugin>();

    public List<LocalPlugin> Removed { get; } = new List<LocalPlugin>();

    public List<string> Calls { get; } = new List<string>();

    public bool RemoveResult { get; set; } = true;

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        switch (targetMethod.Name)
        {
            case "get_Plugins":
                return Plugins;
            case "RemovePlugin":
                var plugin = (LocalPlugin)args![0]!;
                Calls.Add("RemovePlugin:" + plugin.Version);
                if (!RemoveResult)
                {
                    return false;
                }

                Removed.Add(plugin);
                Plugins.Remove(plugin);
                if (plugin.Manifest.Status == PluginStatus.Active)
                {
                    LocalPlugin? other = Plugins
                        .Where(p => p.Id == plugin.Id &&
                            p.Version != plugin.Version &&
                            p.IsEnabledAndSupported)
                        .OrderByDescending(p => p.Version)
                        .FirstOrDefault();
                    if (other is not null)
                    {
                        other.Manifest.Status = PluginStatus.Superseded;
                    }
                }

                return true;
            case "GetPlugin":
                Guid id = args is { Length: > 0 } && args[0] is Guid value ? value : Guid.Empty;
                Calls.Add("GetPlugin:" + id.ToString("D"));
                if (InstalledId == id)
                {
                    return new LocalPlugin(
                        "/tmp/mediabar-original",
                        true,
                        new PluginManifest
                        {
                            Id = id,
                            Name = "Media Bar",
                            Version = "3.1.0.0",
                            Status = PluginStatus.Active,
                        });
                }

                return null;
            default:
                throw new NotImplementedException(targetMethod.Name);
        }
    }
}

public class FakeLibraryManager : DispatchProxy
{
    public List<BaseItem> Items { get; } = new List<BaseItem>();

    public List<Folder> CollectionFolders { get; } = new List<Folder>();

    public LibraryOptions LibraryOptions { get; } = new LibraryOptions();

    public BaseItem? ExistingItem { get; set; }

    public BaseItem? VisibleItem { get; set; }

    public Guid? LastVisibilityCheck { get; private set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        return targetMethod.Name switch
        {
            "GetItemList" => Items,
            "GetCollectionFolders" => CollectionFolders,
            "GetLibraryOptions" => LibraryOptions,
            "GetItemById" when targetMethod.IsGenericMethod => CheckVisibility(args),
            "GetItemById" => ExistingItem,
            _ => throw new NotImplementedException(targetMethod.Name),
        };
    }

    private BaseItem? CheckVisibility(object?[]? args)
    {
        LastVisibilityCheck = args is { Length: > 0 } && args[0] is Guid id
            ? id
            : null;
        return VisibleItem;
    }
}

public class FakeUserManager : DispatchProxy
{
    public User? User { get; set; }

    public int Calls { get; private set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        if (targetMethod.Name == "GetUserById")
        {
            Calls++;
            return User;
        }

        throw new NotImplementedException(targetMethod.Name);
    }
}

sealed class FakeLookup : ITrendingLibraryLookup
{
    public Dictionary<string, string> FoundByTmdb { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public HashSet<string> ValidItemIds { get; } = new HashSet<string>(StringComparer.Ordinal);

    public Dictionary<string, string> RenamedItemIds { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public Dictionary<Guid, HashSet<string>> HiddenItemIds { get; } =
        new Dictionary<Guid, HashSet<string>>();

    public List<Guid> ResolveCalls { get; } = new List<Guid>();

    public string? FindItemId(TrendingCandidate candidate)
    {
        string key = candidate.MediaType + ":" + candidate.TmdbId;
        return FoundByTmdb.TryGetValue(key, out string? itemId) ? itemId : null;
    }

    public TrendingResolution Resolve(TrendingItem cached, Guid userId)
    {
        ResolveCalls.Add(userId);

        if (HiddenItemIds.TryGetValue(userId, out HashSet<string>? hidden) &&
            hidden.Contains(cached.ItemId))
        {
            return TrendingResolution.HiddenItem();
        }

        if (ValidItemIds.Contains(cached.ItemId))
        {
            return TrendingResolution.VisibleItem(cached);
        }

        if (RenamedItemIds.TryGetValue(cached.ItemId, out string? renamed))
        {
            return TrendingResolution.VisibleItem(
                new TrendingItem
                {
                    MediaType = cached.MediaType,
                    TmdbId = cached.TmdbId,
                    ItemId = renamed,
                },
                itemIdChanged: true);
        }

        string? found = FindItemId(new TrendingCandidate
        {
            MediaType = cached.MediaType,
            TmdbId = cached.TmdbId,
        });

        return found is null
            ? TrendingResolution.MissingItem()
            : TrendingResolution.VisibleItem(new TrendingItem
            {
                MediaType = cached.MediaType,
                TmdbId = cached.TmdbId,
                ItemId = found,
            });
    }
}

sealed class FakeTrendingControllerService : ITrendingService
{
    public Guid? LastUserId { get; private set; }

    public bool? LastForce { get; private set; }

    public TrendingResponse GetCurrent(Guid userId)
    {
        LastUserId = userId;
        return new TrendingResponse { Enabled = true };
    }

    public Task<TrendingRefreshResult> RefreshAsync(
        bool force,
        CancellationToken cancellationToken)
    {
        LastForce = force;
        return Task.FromResult(new TrendingRefreshResult
        {
            Configured = true,
            Reachable = true,
        });
    }
}

sealed class FixedTimeProvider : TimeProvider
{
    private readonly DateTimeOffset _now;

    public FixedTimeProvider(DateTimeOffset now)
    {
        _now = now;
    }

    public override DateTimeOffset GetUtcNow() => _now;
}

sealed class FakeTrendingLogoService : ITrendingLogoService
{
    public HashSet<string> WithLogo { get; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    public HashSet<Guid> FailFor { get; } = new HashSet<Guid>();

    public List<Guid> Requests { get; } = new List<Guid>();

    public bool HasLogo(string itemId) => WithLogo.Contains(itemId);

    public Task<LogoRequestOutcome> RequestLogoAsync(
        Guid itemId,
        CancellationToken cancellationToken)
    {
        lock (Requests)
        {
            Requests.Add(itemId);
        }

        if (FailFor.Contains(itemId))
        {
            throw new InvalidOperationException("falha simulada");
        }

        return Task.FromResult(LogoRequestOutcome.Attempted);
    }
}

sealed class CenarioLogos
{
    public CenarioLogos(TimeProvider? time = null)
    {
        Service = new TrendingService(
            new FixedConfigurationProvider(Config),
            Seerr,
            Lookup,
            Store,
            Secrets,
            Logger,
            Logos,
            time);
    }

    public PluginConfiguration Config { get; } = new PluginConfiguration
    {
        TrendingEnabled = true,
        TrendingUrl = "http://seerr:5055",
        TrendingWindow = "week",
        TrendingPages = 2,
        FetchMissingLogos = true,
    };

    public FakeLookup Lookup { get; } = new FakeLookup();

    public FakeSeerrClient Seerr { get; } = new FakeSeerrClient();

    public FakeSeerrApiKeyStore Secrets { get; } = new FakeSeerrApiKeyStore("chave-logos");

    public MemoryTrendingCacheStore Store { get; } = new MemoryTrendingCacheStore();

    public RecordingLogger<TrendingService> Logger { get; } =
        new RecordingLogger<TrendingService>();

    public FakeTrendingLogoService Logos { get; } = new FakeTrendingLogoService();

    public TrendingService Service { get; }

    public string Hash => PluginConfiguration.TrendingSourceHash(
        Config.TrendingUrl,
        Config.TrendingWindow,
        Config.TrendingPages,
        Secrets.Key!);

    public void Add(int tmdbId, Guid itemId, bool hasLogo)
    {
        var candidates = Seerr.Result.Candidates.ToList();
        candidates.Add(new TrendingCandidate
        {
            MediaType = "movie",
            TmdbId = tmdbId,
        });
        Seerr.Result = new SeerrTrendingFetchResult
        {
            Candidates = candidates,
        };

        string item = itemId.ToString("D");
        Lookup.FoundByTmdb[$"movie:{tmdbId}"] = item;
        if (hasLogo)
        {
            Logos.WithLogo.Add(item);
        }
    }
}

public class FakeProviderManager : DispatchProxy
{
    public sealed record QueueCall(
        Guid ItemId,
        MetadataRefreshOptions Options,
        RefreshPriority Priority);

    public sealed record RemoteCall(BaseItem Item, RemoteImageQuery Query);

    public sealed record SaveCall(BaseItem Item, string Url, ImageType Type);

    public List<QueueCall> QueueRefreshes { get; } = new List<QueueCall>();

    public List<RemoteCall> RemoteImageQueries { get; } = new List<RemoteCall>();

    public List<SaveCall> SavedImages { get; } = new List<SaveCall>();

    public IReadOnlyList<RemoteImageInfo> RemoteImages { get; set; } =
        Array.Empty<RemoteImageInfo>();

    public bool ThrowQueueRefresh { get; set; }

    public bool ThrowRemoteImages { get; set; }

    public Action? AfterRemoteImages { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);

        switch (targetMethod.Name)
        {
            case "QueueRefresh":
                if (ThrowQueueRefresh)
                {
                    throw new InvalidOperationException("falha simulada");
                }

                QueueRefreshes.Add(new QueueCall(
                    (Guid)args![0]!,
                    (MetadataRefreshOptions)args[1]!,
                    (RefreshPriority)args[2]!));
                return null;
            case "GetAvailableRemoteImages":
                if (ThrowRemoteImages)
                {
                    throw new InvalidOperationException("falha simulada");
                }

                RemoteImageQueries.Add(new RemoteCall(
                    (BaseItem)args![0]!,
                    (RemoteImageQuery)args[1]!));
                AfterRemoteImages?.Invoke();
                return Task.FromResult<IEnumerable<RemoteImageInfo>>(RemoteImages);
            case "SaveImage" when args is { Length: 5 }:
                SavedImages.Add(new SaveCall(
                    (BaseItem)args[0]!,
                    (string)args[1]!,
                    (ImageType)args[2]!));
                return Task.CompletedTask;
            default:
                throw new NotImplementedException(targetMethod.Name);
        }
    }
}

public class FakeDirectoryService : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        throw new NotImplementedException(targetMethod.Name);
    }
}

sealed class RecordingSeries : Series
{
    public int ImageUpdates { get; private set; }

    public override Task UpdateToRepositoryAsync(
        ItemUpdateType updateReason,
        CancellationToken cancellationToken)
    {
        if (updateReason == ItemUpdateType.ImageUpdate)
        {
            ImageUpdates++;
        }

        return Task.CompletedTask;
    }
}

sealed class RecordingMovie : Movie
{
    public int ImageUpdates { get; private set; }

    public override Task UpdateToRepositoryAsync(
        ItemUpdateType updateReason,
        CancellationToken cancellationToken)
    {
        if (updateReason == ItemUpdateType.ImageUpdate)
        {
            ImageUpdates++;
        }

        return Task.CompletedTask;
    }
}
