#!/usr/bin/env bash
# Confere que o empacotar.sh aceita o pacote bom e recusa pacotes quebrados.

set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

PASS=0
FAIL=0

ok() {
    echo "ok   $1"
    PASS=$((PASS + 1))
}

bad() {
    echo "FAIL $1"
    FAIL=$((FAIL + 1))
}

expect_ok() {
    local name="$1" zipfile="$2"
    if "$ROOT/empacotar.sh" --check "$zipfile" >/dev/null 2>&1; then
        ok "$name"
    else
        bad "$name (recusou um pacote válido)"
    fi
}

expect_fail() {
    local name="$1" zipfile="$2"
    if "$ROOT/empacotar.sh" --check "$zipfile" >/dev/null 2>&1; then
        bad "$name (aceitou um pacote inválido)"
    else
        ok "$name"
    fi
}

unpack() {
    local zipfile="$1" dir="$2"
    rm -rf "$dir"
    mkdir -p "$dir"
    unzip -q "$zipfile" -d "$dir"
}

rezip() {
    local dir="$1" zipfile="$2"
    rm -f "$zipfile"
    (
        cd "$dir"
        zip -q -X -r "$zipfile" .
    )
}

mutate_meta() {
    local source="$1" dest="$2" key="$3" value="$4"
    local work="$TMP/work"
    unpack "$source" "$work"
    python3 - "$work/meta.json" "$key" "$value" <<'PY'
import json
import sys

path, key, raw = sys.argv[1:4]
with open(path, encoding="utf-8") as handle:
    meta = json.load(handle)
meta[key] = json.loads(raw)
with open(path, "w", encoding="utf-8") as handle:
    json.dump(meta, handle, indent=2)
PY
    rezip "$work" "$dest"
}

MEDIABAR_DIST="$TMP/dist" "$ROOT/empacotar.sh" >/dev/null
GOOD="$TMP/dist/MediaBarPlus-12.0.0.zip"

expect_ok "pacote gerado é aceito" "$GOOD"

meta_field() {
    python3 - "$GOOD" "$1" <<'PY'
import json
import sys
import zipfile

with zipfile.ZipFile(sys.argv[1]) as archive:
    meta = json.loads(archive.read("meta.json"))
print(meta[sys.argv[2]])
PY
}

[ "$(meta_field guid)" = "9d98372c-f86d-4053-b058-403201e4484b" ] \
    && ok "GUID do pacote confere" \
    || bad "GUID do pacote nao confere"
[ "$(meta_field name)" = "Media Bar Plus" ] \
    && ok "nome do pacote confere" \
    || bad "nome do pacote nao confere"
[ "$(meta_field owner)" = "Tavares (based on the work of MakD and IAmParadox27)" ] \
    && ok "owner do pacote confere" \
    || bad "owner do pacote nao confere"

mutate_meta "$GOOD" "$TMP/guid.zip" guid '"00000000-0000-0000-0000-000000000000"'
expect_fail "GUID errado é recusado" "$TMP/guid.zip"

mutate_meta "$GOOD" "$TMP/nome.zip" name '"Media Bar"'
expect_fail "nome errado é recusado" "$TMP/nome.zip"

mutate_meta "$GOOD" "$TMP/credito.zip" description '"Slideshow of movies and TV shows on the Jellyfin home page."'
expect_fail "descricao sem credito é recusada" "$TMP/credito.zip"

mutate_meta "$GOOD" "$TMP/timestamp.zip" timestamp '"2026-13-45T99:99:99Z"'
expect_fail "timestamp inválido é recusado" "$TMP/timestamp.zip"

mutate_meta "$GOOD" "$TMP/timestamp-sem-fuso.zip" timestamp '"2026-12-07T00:00:00"'
expect_fail "timestamp sem fuso é recusado" "$TMP/timestamp-sem-fuso.zip"

mutate_meta "$GOOD" "$TMP/autoupdate.zip" autoUpdate 'true'
expect_fail "autoUpdate true é recusado" "$TMP/autoupdate.zip"

mutate_meta "$GOOD" "$TMP/abi.zip" targetAbi '"12.4.0.0"'
expect_fail "targetAbi errado é recusado" "$TMP/abi.zip"

mutate_meta "$GOOD" "$TMP/versao.zip" version '"3.0.2.0"'
expect_fail "versão errada é recusada" "$TMP/versao.zip"

mutate_meta "$GOOD" "$TMP/assemblies.zip" assemblies '"Jellyfin.Plugin.MediaBarPlus.dll"'
expect_fail "assemblies fora de lista é recusado" "$TMP/assemblies.zip"

mutate_meta "$GOOD" "$TMP/assemblies-nome.zip" assemblies '["Jellyfin.Plugin.MediaBar.dll"]'
expect_fail "DLL com nome antigo é recusada" "$TMP/assemblies-nome.zip"

unpack "$GOOD" "$TMP/work"
rm -f "$TMP/work/Jellyfin.Plugin.MediaBarPlus.dll"
rezip "$TMP/work" "$TMP/sem-dll.zip"
expect_fail "zip sem DLL é recusado" "$TMP/sem-dll.zip"

unpack "$GOOD" "$TMP/work"
cp "$TMP/work/Jellyfin.Plugin.MediaBarPlus.dll" "$TMP/work/Jellyfin.Plugin.MediaBarPlus.pdb"
rezip "$TMP/work" "$TMP/com-pdb.zip"
expect_fail "zip com pdb é recusado" "$TMP/com-pdb.zip"

unpack "$GOOD" "$TMP/work"
cp "$TMP/work/Jellyfin.Plugin.MediaBarPlus.dll" "$TMP/work/Jellyfin.Model.dll"
rezip "$TMP/work" "$TMP/dll-extra.zip"
expect_fail "zip com DLL do Jellyfin é recusado" "$TMP/dll-extra.zip"

unpack "$GOOD" "$TMP/work"
mkdir -p "$TMP/pasta/MediaBar_3.0.3.0"
cp "$TMP/work/"* "$TMP/pasta/MediaBar_3.0.3.0/"
(
    cd "$TMP/pasta"
    zip -q -X -r "$TMP/com-pasta.zip" MediaBar_3.0.3.0
)
expect_fail "zip com pasta na raiz é recusado" "$TMP/com-pasta.zip"

echo
echo "pacote: $PASS passaram, $FAIL falharam"
[ "$FAIL" -eq 0 ]
