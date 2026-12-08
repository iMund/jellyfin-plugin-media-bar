#!/usr/bin/env bash
# Gera e confere o pacote do Media Bar Plus para Jellyfin 12.4.
# Uso:
#   ./empacotar.sh                 gera dist/MediaBarPlus-12.0.0.zip
#   ./empacotar.sh --check <zip>   confere um zip já gerado

set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT="$ROOT/src/Jellyfin.Plugin.MediaBar/Jellyfin.Plugin.MediaBar.csproj"
OUT_DIR="$ROOT/src/Jellyfin.Plugin.MediaBar/bin/Release/net10.0"
# MEDIABAR_DIST permite gerar o zip numa pasta temporária (usado nos testes).
DIST="${MEDIABAR_DIST:-$ROOT/dist}"
STAGE="$DIST/stage"
ZIP="$DIST/MediaBarPlus-12.0.0.zip"

DLL_NAME="Jellyfin.Plugin.MediaBarPlus.dll"
JELLYFIN_VERSION="12.0.0"
PLUGIN_VERSION="3.3.0.0"
TARGET_ABI="12.0.0.0"
PLUGIN_GUID="9d98372c-f86d-4053-b058-403201e4484b"
PLUGIN_NAME="Media Bar Plus"

die() {
    echo "erro: $*" >&2
    exit 1
}

find_dotnet() {
    local candidate
    for candidate in \
        "$(command -v dotnet 2>/dev/null || true)" \
        /usr/lib/dotnet/dotnet \
        "$HOME/.dotnet/dotnet"; do
        [ -n "$candidate" ] && [ -x "$candidate" ] || continue
        if "$candidate" --list-sdks 2>/dev/null | grep -q '^10\.'; then
            echo "$candidate"
            return 0
        fi
    done
    return 1
}

build_package() {
    local dotnet
    dotnet="$(find_dotnet)" || die "SDK 10 do .NET não encontrado. Instale o SDK 10 ou coloque o dotnet em ~/.dotnet/dotnet."

    echo "Compilando com $dotnet"
    DOTNET_ROOT="$(dirname "$dotnet")" "$dotnet" build "$PROJECT" \
        -c Release \
        -p:JellyfinVersion="$JELLYFIN_VERSION" \
        -v:minimal

    [ -f "$OUT_DIR/$DLL_NAME" ] || die "a compilação não gerou $DLL_NAME"

    rm -rf "$STAGE"
    mkdir -p "$STAGE"
    install -m 0644 "$OUT_DIR/$DLL_NAME" "$STAGE/$DLL_NAME"
    install -m 0644 "$ROOT/src/logo.png" "$STAGE/logo.png"

    python3 - "$STAGE/meta.json" <<PY
import datetime
import json
import sys

meta = {
    "guid": "$PLUGIN_GUID",
    "name": "$PLUGIN_NAME",
    "description": "Slideshow of movies and TV shows on the Jellyfin home page. Based on the original Media Bar by MakD and IAmParadox27. Uninstall the original Media Bar before installing Media Bar Plus.",
    "overview": "Shows a rotating bar with backdrops, logos and details of movies and TV shows at the top of the Jellyfin home page. Based on the original Media Bar by MakD and IAmParadox27. Uninstall the original Media Bar before installing Media Bar Plus.",
    "owner": "Tavares (based on the work of MakD and IAmParadox27)",
    "category": "General",
    "version": "$PLUGIN_VERSION",
    "targetAbi": "$TARGET_ABI",
    "status": "Active",
    "autoUpdate": False,
    "timestamp": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
    "imagePath": "logo.png",
    "assemblies": ["$DLL_NAME"],
}

with open(sys.argv[1], "w", encoding="utf-8") as handle:
    json.dump(meta, handle, indent=2, ensure_ascii=False)
    handle.write("\n")
PY

    mkdir -p "$DIST"
    rm -f "$ZIP"
    (
        cd "$STAGE"
        zip -q -X "$ZIP" "$DLL_NAME" meta.json logo.png
    )

    echo "Gerado: $ZIP"
}

check_zip() {
    local zipfile="$1"
    [ -f "$zipfile" ] || die "zip não encontrado: $zipfile"

    local tmp
    tmp="$(mktemp -d)"
    trap 'rm -rf "$tmp"' RETURN

    unzip -q "$zipfile" -d "$tmp"

    while IFS= read -r entry; do
        case "$entry" in
            */) die "o zip não pode ter pastas: $entry" ;;
        esac
    done < <(unzip -Z1 "$zipfile")

    for required in "$DLL_NAME" meta.json logo.png; do
        [ -f "$tmp/$required" ] || die "falta $required no zip"
    done

    while IFS= read -r extra; do
        case "$(basename "$extra")" in
            *.pdb) die "o zip não pode levar $(basename "$extra")" ;;
            *.deps.json) die "o zip não pode levar $(basename "$extra")" ;;
        esac
    done < <(find "$tmp" -type f)

    while IFS= read -r dll; do
        [ "$(basename "$dll")" = "$DLL_NAME" ] ||
            die "o zip não pode levar outra DLL: $(basename "$dll")"
    done < <(find "$tmp" -type f -name '*.dll')

    local total
    total="$(find "$tmp" -type f | wc -l)"
    [ "$total" -eq 3 ] || die "o zip deve ter exatamente 3 arquivos; tem $total"

    python3 - "$tmp/meta.json" "$PLUGIN_GUID" "$PLUGIN_VERSION" "$TARGET_ABI" "$PLUGIN_NAME" "$DLL_NAME" <<'PY'
import datetime
import json
import sys

path, guid, version, target_abi, plugin_name, dll_name = sys.argv[1:7]
errors = []

with open(path, encoding="utf-8") as handle:
    meta = json.load(handle)

def need(condition, message):
    if not condition:
        errors.append(message)

need(str(meta.get("guid", "")).lower() == guid.lower(), "guid não confere")
need(meta.get("name") == plugin_name, "name deve ser " + plugin_name)
need(isinstance(meta.get("description"), str) and meta["description"].strip(), "description vazia")
need(isinstance(meta.get("overview"), str) and meta["overview"].strip(), "overview vazia")
need("Based on the original Media Bar by MakD and IAmParadox27." in (meta.get("description") or ""), "description sem o credito")
need("Based on the original Media Bar by MakD and IAmParadox27." in (meta.get("overview") or ""), "overview sem o credito")
need("Uninstall the original Media Bar" in (meta.get("description") or ""), "description sem o aviso do original")
need(isinstance(meta.get("owner"), str) and meta["owner"].strip(), "owner vazio")
need(meta.get("owner") == "Tavares (based on the work of MakD and IAmParadox27)", "owner nao confere")
need(isinstance(meta.get("category"), str) and meta["category"].strip(), "category vazia")
need(meta.get("version") == version, "version deve ser " + version)
need(meta.get("targetAbi") == target_abi, "targetAbi deve ser " + target_abi)
need(meta.get("status") == "Active", "status deve ser Active")
need(meta.get("autoUpdate") is False, "autoUpdate deve ser false")
need(meta.get("imagePath") == "logo.png", "imagePath deve ser logo.png")
need(
    isinstance(meta.get("assemblies"), list)
    and all(isinstance(item, str) for item in meta["assemblies"])
    and meta["assemblies"] == [dll_name],
    "assemblies deve ser [" + dll_name + "]",
)

timestamp = meta.get("timestamp")
valid_timestamp = False
if isinstance(timestamp, str):
    try:
        parsed = datetime.datetime.fromisoformat(timestamp.replace("Z", "+00:00"))
        valid_timestamp = parsed.tzinfo is not None
    except ValueError:
        valid_timestamp = False
need(valid_timestamp, "timestamp deve ser ISO 8601 com fuso (ex.: 2026-12-07T00:00:00Z)")

if errors:
    for message in errors:
        print("erro: " + message, file=sys.stderr)
    sys.exit(1)
PY

    local dotnet
    dotnet="$(find_dotnet)" || die "SDK 10 do .NET não encontrado para conferir a DLL."

    local metadata
    metadata="$(DOTNET_ROOT="$(dirname "$dotnet")" "$dotnet" run \
        --project "$ROOT/tests/plugin-checks/PluginChecks.csproj" \
        -c Release \
        -p:JellyfinVersion="$JELLYFIN_VERSION" \
        -- --metadata "$tmp/$DLL_NAME" 2>/dev/null)" ||
        die "não foi possível ler a versão da DLL"

    grep -qx "version=$PLUGIN_VERSION" <<<"$metadata" ||
        die "a DLL não está na versão $PLUGIN_VERSION"
    grep -qx "tfm=.NETCoreApp,Version=v10.0" <<<"$metadata" ||
        die "a DLL não foi compilada para net10.0"

    local embedded
    embedded="$(strings "$tmp/$DLL_NAME")"

    for resource in \
        Jellyfin.Plugin.MediaBarPlus.Inject.slideshowpure.js \
        Jellyfin.Plugin.MediaBarPlus.Inject.slideshowpure.css \
        Jellyfin.Plugin.MediaBarPlus.Inject.index.html \
        Jellyfin.Plugin.MediaBarPlus.Configuration.config.html; do
        grep -qF "$resource" <<<"$embedded" ||
            die "recurso embutido ausente na DLL: $resource"
    done

    echo "Pacote válido: $zipfile"
}

case "${1:-}" in
    "")
        build_package
        check_zip "$ZIP"
        ;;
    --check)
        [ $# -eq 2 ] || die "uso: $0 --check <zip>"
        check_zip "$2"
        ;;
    *)
        die "uso: $0 [--check <zip>]"
        ;;
esac
