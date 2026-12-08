import { test } from "node:test";
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import path from "node:path";

const REPO = path.resolve(import.meta.dirname, "..");
const css = await readFile(path.join(REPO, "slideshowpure.css"), "utf8");

// Paradas aprovadas na comparação de planos/mockup-fundo-3.4.1.0.png.
const STOPS = [
  ["0.94", "0%"],
  ["0.91", "14%"],
  ["0.82", "30%"],
  ["0.68", "40%"],
  ["0.5", "46%"],
  ["0.22", "52%"],
  ["0", "58%"],
];

function blocksFor(selector) {
  const blocks = [];
  const pattern = new RegExp(
    selector.replace(/[.*+?^${}()|[\]\\]/g, "\\$&") + "\\s*\\{",
    "g",
  );
  for (const match of css.matchAll(pattern)) {
    const open = css.indexOf("{", match.index);
    const close = css.indexOf("}", open);
    blocks.push(css.slice(open + 1, close));
  }
  return blocks;
}

function assertStops(block, label) {
  for (const [alpha, position] of STOPS) {
    const rgba = new RegExp(
      `rgba\\(\\s*0\\s*,\\s*0\\s*,\\s*0\\s*,\\s*${alpha}\\s*\\)\\s+${position}`,
    );
    assert.match(
      block,
      rgba,
      `${label}: parada ${alpha} em ${position} ausente`,
    );
  }
}

test("computador usa o veu horizontal aprovado", () => {
  const [desktop] = blocksFor(".gradient-overlay");
  assert.ok(desktop, "regra .gradient-overlay ausente");
  assert.match(desktop, /background:\s*linear-gradient\(\s*90deg/, "angulo do veu");
  assertStops(desktop, "computador");
});

test("celular usa o mesmo veu de baixo para cima", () => {
  const blocks = blocksFor(".gradient-overlay");
  const mobile = blocks[1];
  assert.ok(mobile, "regra mobile do .gradient-overlay ausente");
  assert.match(
    mobile,
    /background:\s*linear-gradient\(\s*to top/,
    "véu do celular deve subir",
  );
  assertStops(mobile, "celular");
});

test("layout plate mantem o veu fraco do painel opaco", () => {
  const plate = blocksFor(".gradient-overlay").find((block) =>
    block.includes("rgb(29 29 29 / 0.25)"),
  );
  assert.ok(plate, "override do plate ausente");
  assert.match(plate, /130deg/, "angulo do plate mudou");
  assert.ok(
    !plate.includes("0.94"),
    "veu forte nao deve entrar no plate",
  );
});

test("veu base do backdrop continua leve", () => {
  const [backdrop] = blocksFor(".backdrop-overlay");
  assert.ok(backdrop, "regra .backdrop-overlay ausente");
  assert.match(backdrop, /rgba\(\s*0\s*,\s*0\s*,\s*0\s*,\s*0\.2\s*\)/);
});
