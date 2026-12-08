import { test } from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import { execFile } from "node:child_process";
import { promisify } from "node:util";
import { readFile } from "node:fs/promises";
import path from "node:path";

const run = promisify(execFile);
const REPO = path.resolve(import.meta.dirname, "..");
const CHROME = process.env.CHROME || "google-chrome";

// Configuracao base igual a que o servidor injeta na home. Enabled fica
// desligado para o bootstrap nao tentar falar com o Jellyfin; o que interessa
// aqui e a politica de layout e as classes aplicadas.
const BASE_CONFIG = {
  Enabled: "Disabled",
  layoutDesktop: "marquee",
  layoutMobile: "marquee",
  allowUserLayout: true,
};

const SCENARIOS = {
  "computador sem escolha usa padrao do servidor": {
    htmlClass: "layout-desktop",
    config: { layoutDesktop: "plate" },
    expectDevice: "desktop",
    expectLayout: "plate",
  },
  "celular sem escolha usa padrao do celular": {
    htmlClass: "layout-mobile",
    config: { layoutDesktop: "plate", layoutMobile: "marquee" },
    expectDevice: "mobile",
    expectLayout: "marquee",
  },
  "tv usa padrao de computador": {
    htmlClass: "layout-tv",
    config: { layoutDesktop: "plate" },
    expectDevice: "desktop",
    expectLayout: "plate",
  },
  "sem classe usa computador": {
    config: { layoutDesktop: "plate" },
    expectDevice: "desktop",
    expectLayout: "plate",
  },
  "escolha guardada vence": {
    htmlClass: "layout-desktop",
    stored: { __v: 1, layout: "plate" },
    expectDevice: "desktop",
    expectLayout: "plate",
    keepStored: true,
  },
  "classic guardado no celular vale": {
    htmlClass: "layout-mobile",
    stored: { __v: 1, layout: "classic" },
    config: { layoutMobile: "marquee" },
    expectDevice: "mobile",
    expectLayout: "classic",
    keepStored: true,
  },
  "trava ignora escolha guardada": {
    htmlClass: "layout-mobile",
    stored: { __v: 1, layout: "plate" },
    config: {
      layoutDesktop: "plate",
      layoutMobile: "marquee",
      allowUserLayout: false,
      lock: ["layout"],
    },
    expectDevice: "mobile",
    expectLayout: "marquee",
    keepStored: true,
  },
  "trava bloqueia mudanca em runtime": {
    htmlClass: "layout-desktop",
    config: { allowUserLayout: false, lock: ["layout"] },
    expectDevice: "desktop",
    expectLayout: "marquee",
    runtimeLayout: "plate",
    noStoredLayout: true,
  },
  "trava bloqueia URL": {
    htmlClass: "layout-desktop",
    urlLayout: "plate",
    config: { allowUserLayout: false, lock: ["layout"] },
    expectDevice: "desktop",
    expectLayout: "marquee",
  },
  "migracao 3.3 mantem marquee": {
    htmlClass: "layout-desktop",
    stored: { __v: 1, layout: "marquee" },
    oldServer: true,
    expectDevice: "desktop",
    expectLayout: "marquee",
    keepStored: true,
  },
  "servidor antigo sem campos": {
    htmlClass: "layout-mobile",
    oldServer: true,
    expectDevice: "mobile",
    expectLayout: "marquee",
  },
  "auto nao e escolha": {
    htmlClass: "layout-desktop",
    stored: { __v: 1, layout: "auto" },
    config: { layoutDesktop: "plate" },
    expectDevice: "desktop",
    expectLayout: "plate",
    keepStored: true,
  },
  "setConfig muda o layout quando livre": {
    htmlClass: "layout-desktop",
    expectDevice: "desktop",
    expectLayout: "marquee",
    runtimeLayout: "plate",
    expectRuntimeLayout: "plate",
    checkStoredLayout: "plate",
  },
  "troca de classe em runtime": {
    htmlClass: "layout-desktop",
    config: { layoutDesktop: "plate", layoutMobile: "marquee" },
    expectDevice: "desktop",
    expectLayout: "plate",
    changeClassTo: "layout-mobile",
    expectAfterDevice: "mobile",
    expectAfterLayout: "marquee",
  },
  "escrita sspure nao laco": {
    htmlClass: "layout-desktop",
    config: { layoutDesktop: "plate" },
    expectDevice: "desktop",
    expectLayout: "plate",
    spureNoLoop: true,
  },
  "painel oferece os tres nos dois tipos": {
    htmlClass: "layout-mobile",
    expectDevice: "mobile",
    expectLayout: "marquee",
    panelOptions: ["plate", "marquee", "classic"],
  },
  "painel travado mostra aviso": {
    htmlClass: "layout-desktop",
    config: { allowUserLayout: false, lock: ["layout"] },
    expectDevice: "desktop",
    expectLayout: "marquee",
    panelLocked: true,
  },
  "reset volta ao padrao do aparelho": {
    htmlClass: "layout-mobile",
    stored: { __v: 1, layout: "plate" },
    config: { layoutDesktop: "plate", layoutMobile: "marquee" },
    expectDevice: "mobile",
    expectLayout: "plate",
    expectAfterResetLayout: "marquee",
    reset: true,
  },
  "user agent nao decide": {
    htmlClass: "layout-desktop",
    config: { layoutDesktop: "plate" },
    expectDevice: "desktop",
    expectLayout: "plate",
    userAgent:
      "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1",
  },
};

function buildHtml(name) {
  const scenario = SCENARIOS[name];
  if (!scenario) throw new Error(`cenario desconhecido: ${name}`);

  const config = { ...BASE_CONFIG, ...(scenario.config || {}) };
  if (scenario.oldServer) {
    delete config.layoutDesktop;
    delete config.layoutMobile;
    delete config.allowUserLayout;
  }

  const data = {
    name,
    expectDevice: scenario.expectDevice,
    expectLayout: scenario.expectLayout,
    keepStored: Boolean(scenario.keepStored),
    runtimeLayout: scenario.runtimeLayout || null,
    expectRuntimeLayout: scenario.expectRuntimeLayout || null,
    expectAfterResetLayout: scenario.expectAfterResetLayout || null,
    checkStoredLayout: scenario.checkStoredLayout || null,
    noStoredLayout: Boolean(scenario.noStoredLayout),
    changeClassTo: scenario.changeClassTo || null,
    expectAfterDevice: scenario.expectAfterDevice || null,
    expectAfterLayout: scenario.expectAfterLayout || null,
    spureNoLoop: Boolean(scenario.spureNoLoop),
    panelOptions: scenario.panelOptions || null,
    panelLocked: Boolean(scenario.panelLocked),
    reset: Boolean(scenario.reset),
  };

  const htmlClass = scenario.htmlClass ? ` class="${scenario.htmlClass}"` : "";
  const stored = scenario.stored
    ? `localStorage.setItem("mediabar.config", ${JSON.stringify(
        JSON.stringify(scenario.stored),
      )});`
    : "";
  const urlLayout = scenario.urlLayout
    ? `location.hash = "#/home.html?ss_layout=${scenario.urlLayout}";`
    : "";

  return `<!doctype html>
<html${htmlClass}><head><meta charset="utf-8"><title>layout</title>
<script>
${stored}
window.__storedBefore = localStorage.getItem("mediabar.config");
${urlLayout}
window.MediaBarConfig = ${JSON.stringify(config)};
window.__scenarioData = ${JSON.stringify(data)};
window.Image = class {
  set src(value) {
    this._src = value;
    setTimeout(() => {
      if (String(value).includes("broken")) this.onerror && this.onerror();
      else this.onload && this.onload();
    }, 0);
  }
  get src() { return this._src; }
};
</script>
<script src="/slideshowpure.js"></script>
</head><body><pre id="result"></pre>
<script>
(async () => {
  const S = window.slideshowPure;
  const data = window.__scenarioData;
  const write = (ok, detail) => {
    document.getElementById("result").textContent = btoa(
      unescape(encodeURIComponent(JSON.stringify({ ok, detail })))
    );
  };
  const fail = (message) => { throw new Error(message); };
  const assert = (value, message) => { if (!value) fail(message || "assert"); };
  assert.equal = (actual, expected, message) => {
    if (actual !== expected) {
      fail((message || "valor") + ": " + actual + " !== " + expected);
    }
  };
  const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
  const waitFor = async (fn, timeout, label) => {
    const started = Date.now();
    while (Date.now() - started < timeout) {
      try { if (fn()) return; } catch (error) {}
      await wait(20);
    }
    throw new Error("timeout: " + label);
  };

  const storageRaw = () => localStorage.getItem("mediabar.config");
  const mount = () => S.SlideUtils.getOrCreateSlidesContainer();
  const assertLayout = (layout, device, label) => {
    assert.equal(S.LayoutPolicy.current(), layout, label + " layout efetivo");
    assert.equal(S.LayoutPolicy.device(), device, label + " tipo de aparelho");
    const container = mount();
    assert.equal(
      container.classList.contains("layout-plate"),
      layout === "plate",
      label + " classe layout-plate",
    );
    assert.equal(
      container.classList.contains("layout-marquee"),
      layout === "marquee",
      label + " classe layout-marquee",
    );
    const root = document.documentElement;
    assert.equal(
      root.classList.contains("sspure-plate"),
      layout === "plate",
      label + " classe sspure-plate",
    );
    assert.equal(
      root.classList.contains("sspure-marquee"),
      layout === "marquee",
      label + " classe sspure-marquee",
    );
    return container;
  };

  try {
    const rawBefore = window.__storedBefore;
    assertLayout(data.expectLayout, data.expectDevice, "inicial");

    if (data.keepStored) {
      assert.equal(
        storageRaw(),
        rawBefore,
        "localStorage mudou durante a carga",
      );
    }

    if (data.runtimeLayout) {
      S.setConfig({ layout: data.runtimeLayout });
      await wait(30);
      assertLayout(
        data.expectRuntimeLayout || data.expectLayout,
        data.expectDevice,
        "runtime",
      );
      if (data.keepStored) {
        assert.equal(storageRaw(), rawBefore, "localStorage mudou com a trava");
      }
      if (data.noStoredLayout) {
        const stored = JSON.parse(storageRaw() || "{}");
        assert.equal(stored.layout, undefined, "layout foi gravado com a trava");
      }
      if (data.checkStoredLayout) {
        const stored = JSON.parse(storageRaw());
        assert.equal(stored.layout, data.checkStoredLayout, "escolha gravada");
      }
    }

    if (data.panelOptions) {
      const field = S.settings.FIELDS.find((entry) => entry.key === "layout");
      assert(field, "campo layout ausente");
      assert.equal(
        JSON.stringify(field.options.map(([value]) => value)),
        JSON.stringify(data.panelOptions),
        "opcoes do painel",
      );
    }

    if (data.panelLocked) {
      S.settings.build();
      S.settings.sync();
      const control = S.settings.controls.get("layout");
      assert(control, "controle de layout ausente");
      assert(
        control.buttons.every((button) => button.disabled),
        "botoes de layout deveriam estar desabilitados",
      );
      const rows = Array.from(
        S.settings.element.querySelectorAll(".ss-set-row"),
      );
      const row = rows.find((entry) =>
        entry.querySelector(".ss-set-label")?.textContent === "Layout",
      );
      assert(row, "linha do layout ausente");
      assert(row.classList.contains("is-locked"), "linha nao esta travada");
      assert(
        row.textContent.includes("Set by your server administrator"),
        "aviso da trava ausente",
      );
      const active = control.buttons.find((button) =>
        button.classList.contains("is-active"),
      );
      assert(active, "nenhuma opcao ativa");
      assert.equal(active.dataset.value, data.expectLayout, "opcao ativa");
    }

    if (data.spureNoLoop) {
      const container = mount();
      document.documentElement.classList.add("sspure-marquee");
      await wait(400);
      assert(container.isConnected, "escrita sspure removeu o slide");
      document.documentElement.classList.remove("sspure-marquee");
      S.LayoutPolicy.refresh();
    }

    if (data.changeClassTo) {
      const old = mount();
      document.documentElement.classList.remove(
        "layout-desktop",
        "layout-mobile",
        "layout-tv",
      );
      document.documentElement.classList.add(data.changeClassTo);
      await waitFor(() => !old.isConnected, 3000, "slide antigo removido");
      assertLayout(
        data.expectAfterLayout,
        data.expectAfterDevice,
        "depois da troca",
      );
    }

    if (data.reset) {
      S.settings.reset();
      await wait(30);
      assert.equal(storageRaw(), null, "reset nao apagou a escolha");
      assertLayout(
        data.expectAfterResetLayout || data.expectLayout,
        data.expectDevice,
        "depois do reset",
      );
    }

    write(true, { name: data.name });
  } catch (error) {
    write(false, {
      name: window.__scenarioData.name,
      error: String(error),
      stack: error && error.stack,
    });
  }
})();
</script>
</body></html>`;
}

async function runScenario(name) {
  const scenario = SCENARIOS[name];
  const server = http.createServer(async (req, res) => {
    const url = new URL(req.url, "http://localhost");
    if (url.pathname === "/" || url.pathname === "/index.html") {
      res.writeHead(200, { "content-type": "text/html; charset=utf-8" });
      res.end(buildHtml(name));
      return;
    }
    if (url.pathname === "/slideshowpure.js") {
      res.writeHead(200, { "content-type": "text/javascript" });
      res.end(await readFile(path.join(REPO, "slideshowpure.js")));
      return;
    }
    res.writeHead(404);
    res.end();
  });

  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  const port = server.address().port;
  try {
    const args = [
      "--headless=new",
      "--no-sandbox",
      "--disable-gpu",
      "--disable-dev-shm-usage",
      "--window-size=1280,887",
      "--force-device-scale-factor=1",
      "--virtual-time-budget=15000",
      "--dump-dom",
    ];
    if (scenario.userAgent) args.push(`--user-agent=${scenario.userAgent}`);
    args.push(`http://127.0.0.1:${port}/?s=${encodeURIComponent(name)}`);

    const { stdout } = await run(CHROME, args, {
      timeout: 45000,
      maxBuffer: 30 * 1024 * 1024,
    });
    const match = stdout.match(/<pre id="result">([\s\S]*?)<\/pre>/);
    assert.ok(match, "pagina nao gravou resultado");
    return JSON.parse(
      Buffer.from(match[1].trim(), "base64").toString("utf8"),
    );
  } finally {
    server.close();
  }
}

for (const name of Object.keys(SCENARIOS)) {
  test(name, async () => {
    const result = await runScenario(name);
    assert.equal(result.ok, true, JSON.stringify(result.detail));
  });
}
