using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Jellyfin.Plugin.MediaBar.Configuration;
using Jellyfin.Plugin.MediaBar.Controllers;
using Jellyfin.Plugin.MediaBar.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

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
    "../MediaBar",
    "3.0.4.0");

Check("injeta antes de </head>", html.IndexOf("slideshowpure.js", StringComparison.Ordinal) <
    html.IndexOf("</head>", StringComparison.Ordinal));

Check("um só </head>", Count(html, "</head>") == 1, Count(html, "</head>").ToString());
Check("um só link", Count(html, "slideshowpure.css") == 1);
Check("um só script", Count(html, "slideshowpure.js") == 1);
Check("versão na URL", html.Contains("slideshowpure.js?v=3.0.4.0", StringComparison.Ordinal));
Check("base embutida", html.Contains("../MediaBar/slideshowpure.js", StringComparison.Ordinal));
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
    "../MediaBar",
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

var cdnConfig = new PluginConfiguration
{
    VersionString = "2.4.12.0",
    AllowUnpinnedRefs = false,
};

Check("12.4 ignora CDN",
    TransformationPatches.ResolveAssetBaseUrl(cdnConfig, "12.4.0") == "../MediaBar");
Check("10.11 mantém CDN",
    TransformationPatches.ResolveAssetBaseUrl(cdnConfig, "10.11.9") ==
    "https://cdn.jsdelivr.net/gh/IAmParadox27/jellyfin-plugin-media-bar@2.4.12.0");

var embeddedConfig = new PluginConfiguration { VersionString = "embedded" };
Check("10.11 embutido",
    TransformationPatches.ResolveAssetBaseUrl(embeddedConfig, "10.11.9") == "../MediaBar");

Check("sem </head> devolve original",
    TransformationPatches.BuildIndexHtml("<html></html>", Template, config, "../MediaBar", "1") ==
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

Check("versao nula usa embutido", nullVersionResult == "../MediaBar", nullVersionResult);

var injectionVersionConfig = new PluginConfiguration
{
    VersionString = "2.4.12.0\" onload=\"alert(1)",
    AllowUnpinnedRefs = true,
};
Check("versao com aspas usa embutido",
    TransformationPatches.ResolveAssetBaseUrl(injectionVersionConfig, "10.11.9") == "../MediaBar");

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

MethodInfo? webConfigMethod = typeof(MediaBarController).GetMethod("GetWebConfig");
Check("WebConfig exige autenticacao",
    webConfigMethod is not null &&
    webConfigMethod.GetCustomAttributes(true).Any(a => a.GetType().Name == "AuthorizeAttribute"));
Check("Avatar/List removido",
    typeof(MediaBarController).GetMethod("GetAvatarsList") is null);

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
