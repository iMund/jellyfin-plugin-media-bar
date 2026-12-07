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

"$ROOT/empacotar.sh" >/dev/null
GOOD="$ROOT/dist/MediaBar-12.4.0.zip"

expect_ok "pacote gerado é aceito" "$GOOD"

mutate_meta "$GOOD" "$TMP/guid.zip" guid '"00000000-0000-0000-0000-000000000000"'
expect_fail "GUID errado é recusado" "$TMP/guid.zip"

mutate_meta "$GOOD" "$TMP/timestamp.zip" timestamp '"2026-13-45T99:99:99Z"'
expect_fail "timestamp inválido é recusado" "$TMP/timestamp.zip"

mutate_meta "$GOOD" "$TMP/timestamp-sem-fuso.zip" timestamp '"2026-12-07T00:00:00"'
expect_fail "timestamp sem fuso é recusado" "$TMP/timestamp-sem-fuso.zip"

mutate_meta "$GOOD" "$TMP/autoupdate.zip" autoUpdate 'true'
expect_fail "autoUpdate true é recusado" "$TMP/autoupdate.zip"

mutate_meta "$GOOD" "$TMP/abi.zip" targetAbi '"12.0.0.0"'
expect_fail "targetAbi errado é recusado" "$TMP/abi.zip"

mutate_meta "$GOOD" "$TMP/versao.zip" version '"3.0.2.0"'
expect_fail "versão errada é recusada" "$TMP/versao.zip"

mutate_meta "$GOOD" "$TMP/assemblies.zip" assemblies '"Jellyfin.Plugin.MediaBar.dll"'
expect_fail "assemblies fora de lista é recusado" "$TMP/assemblies.zip"

unpack "$GOOD" "$TMP/work"
rm -f "$TMP/work/Jellyfin.Plugin.MediaBar.dll"
rezip "$TMP/work" "$TMP/sem-dll.zip"
expect_fail "zip sem DLL é recusado" "$TMP/sem-dll.zip"

unpack "$GOOD" "$TMP/work"
cp "$TMP/work/Jellyfin.Plugin.MediaBar.dll" "$TMP/work/Jellyfin.Plugin.MediaBar.pdb"
rezip "$TMP/work" "$TMP/com-pdb.zip"
expect_fail "zip com pdb é recusado" "$TMP/com-pdb.zip"

unpack "$GOOD" "$TMP/work"
cp "$TMP/work/Jellyfin.Plugin.MediaBar.dll" "$TMP/work/Jellyfin.Model.dll"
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
