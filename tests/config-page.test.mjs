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

const SERVER_CONFIG = {
  Enabled: "Enabled",
  UseAvatarsFile: true,
  AllowUnpinnedRefs: true,
  AvatarsPlaylist: "Minha Lista",
  VersionString: "embedded",
  WebConfig: {
    ImageSvgs: {
      ImdbLogo: "<svg>imdb</svg>",
      TomatoLogo: "tomate",
      FreshTomato: null,
      RottenTomato: "podre",
    },
    ShuffleInterval: 4321,
    RetryInterval: 1234,
    MinSwipeDistance: 77,
    LoadingCheckInterval: 888,
    MaxPlotLength: 55,
    MaxMovies: 6,
    MaxTvShows: -1,
    MaxItems: 9,
    PreloadCount: 2,
    FadeTransitionDuration: 700,
    SlideAnimationEnabled: true,
    EnableTrailers: true,
    SyncPageBackdrop: true,
  },
};

const SCENARIOS = {
  "carrega a configuracao no formulario": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    assert.equal(
      document.querySelector("[data-id=enabledSelect]").value,
      "Enabled",
      "select Enabled",
    );
    assert.equal(
      document.querySelector("[data-id=chkUseAvatarsFile]").checked,
      true,
      "UseAvatarsFile",
    );
    assert.equal(
      document.querySelector("[data-id=chkAllowUnpinnedRefs]").checked,
      true,
      "AllowUnpinnedRefs",
    );
    assert.equal(
      document.querySelector("[data-id=txtAvatarsPlaylist]").value,
      "Minha Lista",
      "AvatarsPlaylist",
    );
    assert.equal(
      document.querySelector("[data-id=txtVersionString]").value,
      "embedded",
      "VersionString",
    );
    assert.equal(
      document.querySelector("[data-id=numRetryInterval]").value,
      "1234",
      "RetryInterval",
    );
    assert.equal(
      document.querySelector("[data-id=numMinSwipeDistance]").value,
      "77",
      "MinSwipeDistance",
    );
    assert.equal(
      document.querySelector("[data-id=numLoadingCheckInterval]").value,
      "888",
      "LoadingCheckInterval",
    );
    assert.equal(
      document.querySelector("[data-id=numMaxPlotLength]").value,
      "55",
      "MaxPlotLength",
    );
    assert.equal(
      document.querySelector("[data-id=numMaxMovies]").value,
      "6",
      "MaxMovies",
    );
    assert.equal(
      document.querySelector("[data-id=numMaxTvShows]").value,
      "-1",
      "MaxTvShows",
    );
    assert.equal(
      document.querySelector("[data-id=numMaxItems]").value,
      "9",
      "MaxItems",
    );
    assert.equal(
      document.querySelector("[data-id=numPreloadCount]").value,
      "2",
      "PreloadCount",
    );
    assert.equal(
      document.querySelector("[data-id=numFadeTransitionDuration]").value,
      "700",
      "FadeTransitionDuration",
    );
    assert.equal(
      document.querySelector("[data-id=chkSlideAnimationEnabled]").checked,
      true,
      "SlideAnimationEnabled",
    );
    assert.equal(
      document.querySelector("[data-id=chkEnableTrailers]").checked,
      true,
      "EnableTrailers",
    );
    assert.equal(
      document.querySelector("[data-id=chkSyncPageBackdrop]").checked,
      true,
      "SyncPageBackdrop",
    );

    const tab = document.querySelector('[data-tab="web-config"]');
    tab.click();
    assert.equal(
      document.getElementById("web-config").style.display,
      "block",
      "aba web config nao abriu",
    );
    assert.equal(
      document.getElementById("general").style.display,
      "none",
      "aba geral nao fechou",
    );

    write(true, {});
  },

  "salvar preserva os svgs e o backdrop": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(() => window.__saved.length === 1, 4000, "envio");

    const { id, config } = window.__saved[0];

    assert.equal(
      id,
      "08f615ea-2107-4f04-89cc-091035f54448",
      "id do plugin mudou",
    );
    assert.equal(config.Enabled, "Enabled", "Enabled");
    assert.equal(config.UseAvatarsFile, true, "UseAvatarsFile");
    assert.equal(config.AllowUnpinnedRefs, true, "AllowUnpinnedRefs");
    assert.equal(config.AvatarsPlaylist, "Minha Lista", "AvatarsPlaylist");
    assert.equal(config.VersionString, "embedded", "VersionString");

    assert.equal(
      JSON.stringify(config.WebConfig.ImageSvgs),
      JSON.stringify(window.__serverConfig.WebConfig.ImageSvgs),
      "ImageSvgs nao voltaram iguais",
    );

    assert.equal(config.WebConfig.ShuffleInterval, 4321, "ShuffleInterval");
    assert.equal(config.WebConfig.RetryInterval, 1234, "RetryInterval");
    assert.equal(config.WebConfig.MinSwipeDistance, 77, "MinSwipeDistance");
    assert.equal(
      config.WebConfig.LoadingCheckInterval,
      888,
      "LoadingCheckInterval",
    );
    assert.equal(config.WebConfig.MaxPlotLength, 55, "MaxPlotLength");
    assert.equal(config.WebConfig.MaxMovies, 6, "MaxMovies");
    assert.equal(config.WebConfig.MaxTvShows, -1, "MaxTvShows");
    assert.equal(config.WebConfig.MaxItems, 9, "MaxItems");
    assert.equal(config.WebConfig.PreloadCount, 2, "PreloadCount");
    assert.equal(
      config.WebConfig.FadeTransitionDuration,
      700,
      "FadeTransitionDuration",
    );
    assert.equal(
      config.WebConfig.SlideAnimationEnabled,
      true,
      "SlideAnimationEnabled",
    );
    assert.equal(config.WebConfig.EnableTrailers, true, "EnableTrailers");
    assert.equal(
      config.WebConfig.SyncPageBackdrop,
      true,
      "SyncPageBackdrop",
    );
    assert.equal(
      window.__processed,
      1,
      "resultado do salvamento nao foi processado",
    );

    write(true, {});
  },

  "salvar reflete o que o usuario mudou": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    document.querySelector("[data-id=chkSyncPageBackdrop]").checked = false;
    document.querySelector("[data-id=chkEnableTrailers]").checked = false;
    document.querySelector("[data-id=numShuffleInterval]").value = "6000";
    document.querySelector("[data-id=numMaxItems]").value = "12";

    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(() => window.__saved.length === 1, 4000, "envio");

    const { config } = window.__saved[0];
    assert.equal(
      config.WebConfig.SyncPageBackdrop,
      false,
      "mudanca do backdrop nao foi salva",
    );
    assert.equal(
      config.WebConfig.EnableTrailers,
      false,
      "mudanca dos trailers nao foi salva",
    );
    assert.equal(config.WebConfig.ShuffleInterval, 6000, "intervalo");
    assert.equal(config.WebConfig.MaxItems, 12, "max items");
    assert.equal(
      JSON.stringify(config.WebConfig.ImageSvgs),
      JSON.stringify(window.__serverConfig.WebConfig.ImageSvgs),
      "ImageSvgs sumiram ao salvar mudancas",
    );

    write(true, {});
  },

  "funciona sem window.MediaBarConfig": async () => {
    assert.equal(
      typeof window.MediaBarConfig,
      "undefined",
      "o global nao deveria existir neste cenario",
    );

    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(() => window.__saved.length === 1, 4000, "envio");

    const { config } = window.__saved[0];
    assert.equal(
      JSON.stringify(config.WebConfig.ImageSvgs),
      JSON.stringify(window.__serverConfig.WebConfig.ImageSvgs),
      "ImageSvgs sumiram sem o global",
    );

    write(true, {});
  },

  "reabilita com a config desabilitada": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    const select = document.querySelector("[data-id=enabledSelect]");
    assert.equal(select.value, "Disabled", "config deveria vir desabilitada");

    select.value = "Enabled";
    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(() => window.__saved.length === 1, 4000, "envio");

    assert.equal(
      window.__saved[0].config.Enabled,
      "Enabled",
      "a pagina nao reabilitou o plugin",
    );

    write(true, {});
  },

  "save bloqueado antes do load": async () => {
    const save = document.querySelector("#saveConfig");
    assert.equal(save.disabled, true, "save habilitado antes do load");

    save.click();
    await wait(150);
    assert.equal(window.__saved.length, 0, "salvou antes do load");

    await waitFor(() => !save.disabled, 4000, "save habilitado depois do load");

    save.click();
    await waitFor(() => window.__saved.length === 1, 4000, "envio");

    write(true, {});
  },

  "save continua bloqueado se o load falhar": async () => {
    await wait(150);

    const save = document.querySelector("#saveConfig");
    assert.equal(save.disabled, true, "save habilitado com load falhando");

    save.click();
    await wait(150);
    assert.equal(window.__saved.length, 0, "salvou com load falhando");

    write(true, {});
  },

  "aplica svg seguro": async () => {
    const S = window.slideshowPure;
    const changed = S.applyConfig(
      {
        ImageSvgs: {
          FreshTomato:
            '<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" viewBox="0 0 10 10"><defs><linearGradient id="g"><stop offset="0" stop-color="#fff"/></linearGradient><path id="p" d="M0 0h1v1z"/></defs><use xlink:href="#p"/><path d="M0 0h10v10z" fill="url(#g)"/></svg>',
        },
      },
      { trusted: true, label: "teste" },
    );

    assert.ok(changed.includes("IMAGE_SVG"), "svg seguro nao aplicado");
    assert.ok(
      S.CONFIG.IMAGE_SVG.freshTomato.includes("<path"),
      "path sumiu",
    );
    assert.ok(
      S.CONFIG.IMAGE_SVG.freshTomato.includes("linearGradient"),
      "gradiente sumiu",
    );
    assert.ok(
      S.CONFIG.IMAGE_SVG.freshTomato.includes("<use"),
      "uso local sumiu",
    );
    assert.ok(
      S.CONFIG.IMAGE_SVG.freshTomato.includes('href="#p"'),
      "href local sumiu",
    );
    write(true, {});
  },

  "neutraliza svg perigoso": async () => {
    const S = window.slideshowPure;
    const payloads = [
      '<svg xmlns="http://www.w3.org/2000/svg" onload="window.__xss=1"><path d="M0 0h1v1z"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><script>window.__xss=2</script><path d="M0 0h1v1z"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><foreignObject><iframe src="javascript:window.__xss=3"></iframe></foreignObject><path d="M0 0h1v1z"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><a href="javascript:window.__xss=4"><path d="M0 0h1v1z"/></a></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg" style="background:url(javascript:window.__xss=5)"><path d="M0 0h1v1z"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><image href="https://example.invalid/x.svg"/><path d="M0 0h1v1z"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><use href="https://example.invalid/x.svg#p"/><path d="M0 0h1v1z"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><use href="#fora"/><path d="M0 0h1v1z"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink"><use xlink:href="#fora"/><path d="M0 0h1v1z"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><g onload="window.__xss=10"><path d="M0 0h1v1z"/></g></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><path d="M0 0h1v1z" fill="url(&#106;avascript:window.__xss=11)"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><set attributeName="onload" to="window.__xss=12"/><path d="M0 0h1v1z"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><animate attributeName="href" values="javascript:window.__xss=13"/><path d="M0 0h1v1z"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><![CDATA[<script>window.__xss=14</script>]]><path d="M0 0h1v1z"/></svg>',
      '<svg xmlns="http://www.w3.org/2000/svg"><path d="M0 0h1v1z" fill="url(https://example.invalid/x)"/></svg>',
    ];

    for (const payload of payloads) {
      S.applyConfig(
        { ImageSvgs: { RottenTomato: payload } },
        { trusted: true, label: "teste" },
      );
      const clean = S.CONFIG.IMAGE_SVG.rottenTomato;
      assert.ok(!/on\w+\s*=/i.test(clean), "evento sobrou: " + clean);
      assert.ok(!/<script/i.test(clean), "script sobrou: " + clean);
      assert.ok(
        !/<foreignObject/i.test(clean),
        "foreignObject sobrou: " + clean,
      );
      assert.ok(!/<image/i.test(clean), "image sobrou: " + clean);
      assert.ok(!clean.includes("#fora"), "use sem alvo sobrou: " + clean);
      assert.ok(!/\bjavascript:/i.test(clean), "javascript sobrou: " + clean);
      assert.ok(!/\bstyle\s*=/i.test(clean), "style sobrou: " + clean);
      assert.ok(clean.startsWith("<svg"), "svg invalido: " + clean);
    }

    const line = S.SlideCreator.createSpecLine({ CriticRating: 90 });
    document.body.appendChild(line);
    await wait(50);
    assert.equal(window.__xss, undefined, "svg executou script");
    assert.equal(line.querySelector("script"), null, "script no DOM");
    assert.equal(line.querySelector("iframe"), null, "iframe no DOM");
    write(true, {});
  },

  "svg sem desenho mantem o padrao": async () => {
    const S = window.slideshowPure;
    const before = S.CONFIG.IMAGE_SVG.freshTomato;
    S.applyConfig(
      {
        ImageSvgs: {
          FreshTomato:
            '<svg xmlns="http://www.w3.org/2000/svg"><script>window.__xss=9</script></svg>',
        },
      },
      { trusted: true, label: "teste" },
    );

    assert.equal(
      S.CONFIG.IMAGE_SVG.freshTomato,
      before,
      "svg sem desenho substituiu o padrao",
    );
    write(true, {});
  },

  "chave herdada nao vira svg": async () => {
    const S = window.slideshowPure;
    S.applyConfig(
      {
        ImageSvgs: {
          ["constructor"]:
            '<svg xmlns="http://www.w3.org/2000/svg"><path d="M0 0h1v1z"/></svg>',
        },
      },
      { trusted: true, label: "teste" },
    );

    assert.equal(
      Object.prototype.hasOwnProperty.call(S.CONFIG.IMAGE_SVG, "constructor"),
      false,
      "constructor virou chave de svg",
    );
    write(true, {});
  },
};

const CONFIG_HTML = await readFile(
  path.join(REPO, "src/Jellyfin.Plugin.MediaBar/Configuration/config.html"),
  "utf8",
);

const SCENARIO_FLAGS = {
  "funciona sem window.MediaBarConfig": { skipMediaBarConfig: true },
  "reabilita com a config desabilitada": { serverEnabled: "Disabled" },
  "save bloqueado antes do load": { loadDelay: 800 },
  "save continua bloqueado se o load falhar": { loadFailure: true },
};

const FAKES = (scenario) => {
  const flags = SCENARIO_FLAGS[scenario] || {};
  const serverEnabled = flags.serverEnabled
    ? `window.__serverConfig.Enabled = ${JSON.stringify(flags.serverEnabled)};`
    : "";
  const mediaBarConfig = flags.skipMediaBarConfig
    ? ""
    : "window.MediaBarConfig = structuredClone(window.__serverConfig);";

  return `<script>
window.__scenario = ${JSON.stringify(scenario)};
window.__saved = [];
window.__processed = 0;
window.__serverConfig = ${JSON.stringify(SERVER_CONFIG)};
${serverEnabled}
${mediaBarConfig}
window.__loadDelay = ${flags.loadDelay || 0};
window.__loadFailure = ${Boolean(flags.loadFailure)};
window.Dashboard = {
  showLoadingMsg() {},
  hideLoadingMsg() {},
  processPluginConfigurationUpdateResult() {
    window.__processed += 1;
  },
};
window.ApiClient = {
  isLoggedIn: () => false,
  getPluginConfiguration(id) {
    window.__loadId = id;
    const respond = () => {
      if (window.__loadFailure) throw new Error("falha de teste");
      return structuredClone(window.__serverConfig);
    };
    if (window.__loadDelay > 0) {
      return new Promise((resolve, reject) => {
        setTimeout(() => {
          try {
            resolve(respond());
          } catch (error) {
            reject(error);
          }
        }, window.__loadDelay);
      });
    }
    return Promise.resolve().then(respond);
  },
  updatePluginConfiguration(id, config) {
    window.__saved.push({ id, config: structuredClone(config) });
    return Promise.resolve();
  },
};
</script>`;
};

const RUNNER = `<script>
(async () => {
  const resultEl = document.createElement("pre");
  resultEl.id = "result";
  document.body.appendChild(resultEl);

  const write = (ok, detail) => {
    const payload = JSON.stringify({ ok, detail });
    resultEl.textContent = btoa(unescape(encodeURIComponent(payload)));
  };
  const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
  const waitFor = async (fn, timeout, label) => {
    const started = Date.now();
    while (Date.now() - started < timeout) {
      if (fn()) return true;
      await wait(20);
    }
    throw new Error("timeout: " + label);
  };
  const assert = (value, message) => {
    if (!value) throw new Error(message || "assert");
  };
  assert.ok = assert;
  assert.equal = (actual, expected, message) => {
    if (actual !== expected) {
      throw new Error(message || actual + " !== " + expected);
    }
  };

  const scenarios = {
    ${Object.entries(SCENARIOS)
      .map(
        ([name, fn]) =>
          `${JSON.stringify(name)}: ${fn
            .toString()
            .replace(/<\/script>/gi, "<\\/script>")}`,
      )
      .join(",\n")}
  };

  try {
    const scenario = window.__scenario;
    if (!Object.hasOwn(scenarios, scenario)) {
      throw new Error("cenario desconhecido: " + scenario);
    }

    await scenarios[scenario]();
  } catch (error) {
    write(false, { error: String(error), stack: error && error.stack });
  }
})();
</script>`;

const pageFor = (name) =>
  CONFIG_HTML.replace("<body>", `<body>\n${FAKES(name)}`).replace(
    "</body>",
    `<script src="/slideshowpure.js"></script>\n${RUNNER}\n</body>`,
  );

async function runScenario(name) {
  const page = pageFor(name);

  const server = http.createServer(async (req, res) => {
    const url = new URL(req.url, "http://localhost");
    if (url.pathname === "/" || url.pathname === "/config-page.html") {
      res.writeHead(200, { "content-type": "text/html; charset=utf-8" });
      res.end(page);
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
  const url = `http://127.0.0.1:${port}/`;
  let dom = "";
  try {
    const { stdout, stderr } = await run(
      CHROME,
      [
        "--headless=new",
        "--no-sandbox",
        "--disable-gpu",
        "--disable-dev-shm-usage",
        "--virtual-time-budget=15000",
        "--dump-dom",
        url,
      ],
      { timeout: 45000, maxBuffer: 30 * 1024 * 1024 },
    );
    dom = stdout;
    if (stderr) {
      const relevant = stderr
        .split("\n")
        .filter((line) => line.includes("CONSOLE") || line.includes("Uncaught"))
        .join("\n");
      if (relevant) process.stderr.write(relevant + "\n");
    }
  } finally {
    server.close();
  }

  const match = dom.match(/<pre id="result">([\s\S]*?)<\/pre>/);
  assert.ok(match, "pagina nao gravou resultado");
  const raw = Buffer.from(match[1].trim(), "base64").toString("utf8");
  return JSON.parse(raw);
}

for (const name of Object.keys(SCENARIOS)) {
  test(name, async () => {
    const result = await runScenario(name);
    assert.equal(result.ok, true, JSON.stringify(result.detail, null, 2));
  });
}
