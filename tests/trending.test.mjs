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

const IDS = Array.from({ length: 6 }, (_, i) => {
  const n = String(i + 1).padStart(12, "0");
  return `aaaaaaaa-bbbb-cccc-dddd-${n}`;
});

const [ID1, ID2, ID3, ID4, ID5, ID6] = IDS;

const toN = (id) => id.replace(/-/g, "");
const toUpperD = (id) => id.toUpperCase();
const toUpperN = (id) => toN(id).toUpperCase();

const ITEMS = IDS.map((id, i) => ({
  Id: id,
  Name: `Item ${i + 1}`,
  Type: i % 2 ? "Series" : "Movie",
  Overview: `Sinopse do item ${i + 1}.`,
  Genres: ["Drama"],
  ProductionYear: 2020 + i,
  OfficialRating: "PG-13",
  CommunityRating: 7.5,
  RunTimeTicks: 72000000000,
  ImageTags: { Logo: `logo${i}`, Primary: `primary${i}` },
  BackdropImageTags: [`backdrop${i}`],
  UserData: { IsFavorite: false, PlayedPercentage: 0 },
  LocalTrailerCount: 0,
  RemoteTrailers: [],
  MediaSources: [],
}));

const BASE_CONFIG = {
  ShuffleInterval: 600000,
  FadeTransitionDuration: 1,
  EnableTrailers: false,
  SlideAnimationEnabled: false,
  ShowLoadingScreen: false,
  RetryInterval: 20,
  AuthFastPollIntervalMs: 10,
  LoadingCheckInterval: 20,
  RememberOrderForSession: false,
  MeasureStartup: false,
  PauseOnHover: false,
  TransitionWatchdogMs: 1500,
  MaxItems: 50,
};

const SCENARIOS = {
  "em alta mantem a ordem do seerr": async () => {
    const S = await ready();
    assert.deepEqual(S.STATE.slideshow.itemIds, [ID3, ID1, ID2]);
    assert.equal(S.STATE.slideshow.resumeIndex, 0, "indice de retomada");
    assert.equal(S.STATE.slideshow.currentSlideIndex, 0, "slide inicial");
    const slide = document.querySelector(".slide.active");
    assert.equal(slide?.dataset.itemId, ID3, "primeiro slide");
    write(true, { order: S.STATE.slideshow.itemIds });
  },

  "em alta entende ids com e sem hifen": async () => {
    const S = await ready();
    const withoutHyphen = (id) => id.replace(/-/g, "");
    assert.equal(S.STATE.slideshow.trendingActive, true, "modo em alta");
    assert.equal(S.STATE.slideshow.totalItems, 3, "itens do em alta");
    assert.deepEqual(
      S.STATE.slideshow.itemIds,
      [ID3, ID1, ID2].map(withoutHyphen),
    );
    const slide = document.querySelector(".slide.active");
    assert.equal(slide?.dataset.itemId, withoutHyphen(ID3), "primeiro slide");
    write(true, { order: S.STATE.slideshow.itemIds });
  },

  "em alta entende ids sem hifen no trending": async () => {
    const S = await ready();
    assert.equal(S.STATE.slideshow.trendingActive, true, "modo em alta");
    assert.equal(S.STATE.slideshow.totalItems, 3, "itens do em alta");
    assert.deepEqual(S.STATE.slideshow.itemIds, [ID3, ID1, ID2]);
    const slide = document.querySelector(".slide.active");
    assert.equal(slide?.dataset.itemId, ID3, "primeiro slide");
    write(true, { order: S.STATE.slideshow.itemIds });
  },

  "em alta vazio usa a biblioteca": async () => {
    const S = await ready();
    assert.ok(S.STATE.slideshow.totalItems > 0, "biblioteca vazia");
    write(true, { count: S.STATE.slideshow.totalItems });
  },

  "em alta com 500 usa a biblioteca": async () => {
    const S = await ready();
    assert.ok(S.STATE.slideshow.totalItems > 0, "biblioteca vazia");
    write(true, { count: S.STATE.slideshow.totalItems });
  },

  "em alta com 404 usa a biblioteca": async () => {
    const S = await ready();
    assert.ok(S.STATE.slideshow.totalItems > 0, "biblioteca vazia");
    write(true, { count: S.STATE.slideshow.totalItems });
  },

  "em alta descarta item sem logo": async () => {
    const S = await ready();
    assert.deepEqual(S.STATE.slideshow.itemIds, [ID1, ID3]);
    write(true, { order: S.STATE.slideshow.itemIds });
  },

  "em alta sem nenhum logo usa a biblioteca": async () => {
    const S = await ready();
    assert.ok(S.STATE.slideshow.totalItems > 0, "biblioteca vazia");
    assert.equal(
      S.STATE.slideshow.itemIds.includes(ID1),
      false,
      "item sem logo apareceu",
    );
    write(true, { count: S.STATE.slideshow.totalItems });
  },

  "em alta desligado usa a playlist": async () => {
    const S = await ready();
    assert.deepEqual(S.STATE.slideshow.itemIds, [ID4]);
    write(true, { order: S.STATE.slideshow.itemIds });
  },

  "em alta vence a playlist": async () => {
    const S = await ready();
    assert.deepEqual(S.STATE.slideshow.itemIds, [ID2, ID1]);
    write(true, { order: S.STATE.slideshow.itemIds });
  },

  "em alta vazio deixa a playlist vencer": async () => {
    const S = await ready();
    assert.deepEqual(S.STATE.slideshow.itemIds, [ID4]);
    write(true, { order: S.STATE.slideshow.itemIds });
  },

  "em alta corta no maxItems": async () => {
    const S = await ready();
    assert.deepEqual(S.STATE.slideshow.itemIds, [ID1, ID2]);
    write(true, { order: S.STATE.slideshow.itemIds });
  },

  "intervalo padrao de 5 s": async () => {
    const S = await ready();
    assert.equal(S.CONFIG.shuffleInterval, 5000, "intervalo padrao");
    write(true, { interval: S.CONFIG.shuffleInterval });
  },

  "intervalo gravado vence": async () => {
    const S = await ready();
    assert.equal(S.CONFIG.shuffleInterval, 7000, "intervalo gravado");
    write(true, { interval: S.CONFIG.shuffleInterval });
  },

  "em alta pula item ausente no servidor": async () => {
    const S = await ready();
    assert.deepEqual(S.STATE.slideshow.itemIds, [ID1, ID3]);
    write(true, { order: S.STATE.slideshow.itemIds });
  },

  "em alta nao grava a ordem de sessao": async () => {
    const S = await ready();
    assert.deepEqual(S.STATE.slideshow.itemIds, [ID3, ID1, ID2]);
    assert.equal(S.STATE.slideshow.currentSlideIndex, 0, "slide inicial");

    S.SlideshowManager.nextSlide();
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex === 1,
      4000,
      "segundo slide do em alta",
    );
    S.SlideshowManager.nextSlide();
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex === 2,
      4000,
      "terceiro slide do em alta",
    );

    const stored = JSON.parse(sessionStorage.getItem("slideshowpure_order"));
    assert.deepEqual(stored.ids, [ID4, ID5], "lista antiga sobrescrita");
    assert.equal(stored.index, 1, "indice antigo sobrescrito");
    write(true, { order: S.STATE.slideshow.itemIds });
  },

  "playlist depois do em alta usa a ordem dela": async () => {
    const S = await ready();
    assert.deepEqual(S.STATE.slideshow.itemIds, [ID3, ID1, ID2]);

    window.__trending = { enabled: false, updatedAt: null, items: [] };
    window.__listText = `${ID4}\n${ID5}`;
    await S.SlideshowManager.loadSlideshowData();
    await waitFor(
      () => S.STATE.slideshow.totalItems === 2,
      6000,
      "playlist carregada",
    );

    assert.deepEqual([...S.STATE.slideshow.itemIds].sort(), [ID4, ID5].sort());
    const stored = JSON.parse(sessionStorage.getItem("slideshowpure_order"));
    assert.deepEqual([...stored.ids].sort(), [ID4, ID5].sort());
    write(true, { order: S.STATE.slideshow.itemIds });
  },

  "biblioteca continua retomando de onde parou": async () => {
    const S = await ready();
    const original = [...S.STATE.slideshow.itemIds];
    assert.equal(original.length, 6, "itens da biblioteca");

    S.SlideshowManager.nextSlide();
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex === 1,
      4000,
      "segundo slide",
    );
    S.SlideshowManager.nextSlide();
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex === 2,
      4000,
      "terceiro slide",
    );

    await S.SlideshowManager.loadSlideshowData();
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex === 2,
      6000,
      "retomada no terceiro slide",
    );
    assert.deepEqual(S.STATE.slideshow.itemIds, original);
    write(true, { index: S.STATE.slideshow.currentSlideIndex });
  },
};

const SCENARIO_CONFIG = {
  "intervalo padrao de 5 s": {
    ShuffleInterval: -1,
  },
  "intervalo gravado vence": {
    ShuffleInterval: 7000,
  },
  "em alta descarta item sem logo": {
    __trending: { enabled: true, items: [ID1, ID2, ID3] },
    __noLogoIds: [ID2],
  },
  "em alta sem nenhum logo usa a biblioteca": {
    __trending: { enabled: true, items: [ID1, ID2] },
    __noLogoIds: [ID1, ID2],
  },
  "em alta desligado usa a playlist": {
    __trending: { enabled: false, items: [ID1, ID2] },
    __listText: ID4,
  },
  "em alta vence a playlist": {
    __trending: { enabled: true, items: [ID2, ID1] },
    __listText: ID4,
  },
  "em alta vazio deixa a playlist vencer": {
    __trending: { enabled: true, items: [] },
    __listText: ID4,
  },
  "em alta corta no maxItems": {
    __trending: { enabled: true, items: [ID1, ID2, ID3] },
    MaxItems: 2,
  },
  "em alta pula item ausente no servidor": {
    __trending: { enabled: true, items: [ID1, ID2, ID3] },
    __missingIds: [ID2],
  },
  "em alta nao grava a ordem de sessao": {
    __trending: { enabled: true, items: [ID3, ID1, ID2] },
    RememberOrderForSession: true,
    __sessionOrder: { ids: [ID4, ID5], index: 1 },
  },
  "playlist depois do em alta usa a ordem dela": {
    __trending: { enabled: true, items: [ID3, ID1, ID2] },
    RememberOrderForSession: true,
  },
  "biblioteca continua retomando de onde parou": {
    __trending: { enabled: true, items: [] },
    RememberOrderForSession: true,
  },
  "em alta mantem a ordem do seerr": {
    __trending: { enabled: true, items: [ID3, ID1, ID2] },
  },
  "em alta entende ids com e sem hifen": {
    __trending: {
      enabled: true,
      items: [ID3, ID1, ID2].map(toUpperD),
    },
    __itemsIdFormat: "N",
  },
  "em alta entende ids sem hifen no trending": {
    __trending: {
      enabled: true,
      items: [ID3, ID1, ID2].map(toUpperN),
    },
    __itemsIdFormat: "D",
  },
  "em alta vazio usa a biblioteca": {
    __trending: { enabled: true, items: [] },
  },
  "em alta com 500 usa a biblioteca": {
    __trendingMode: "error",
  },
  "em alta com 404 usa a biblioteca": {
    __trendingMode: "404",
  },
};

const configFor = (name) => {
  const scenario = SCENARIO_CONFIG[name] || {};
  const {
    __trending,
    __listText,
    __noLogoIds,
    __missingIds,
    __trendingMode,
    __sessionOrder,
    ...config
  } = scenario;
  return {
    ...BASE_CONFIG,
    ...config,
  };
};

const html = (name) => {
  const scenario = SCENARIO_CONFIG[name] || {};
  const trending = scenario.__trending || { enabled: true, items: [] };
  const listText = scenario.__listText ?? null;
  const noLogoIds = scenario.__noLogoIds || [];
  const missingIds = scenario.__missingIds || [];
  const trendingMode = scenario.__trendingMode || "ok";
  const itemsIdFormat = scenario.__itemsIdFormat || "D";
  const items = ITEMS.map((item) => ({
    ...item,
    Id: itemsIdFormat === "N" ? toN(item.Id) : item.Id,
  }));
  const sessionOrder = scenario.__sessionOrder
    ? `sessionStorage.setItem("slideshowpure_order", ${JSON.stringify(
        JSON.stringify(scenario.__sessionOrder),
      )});`
    : "";

  return `<!doctype html>
<html lang="pt-BR"><head><meta charset="utf-8"><title>teste</title></head>
<body>
<div class="page"></div>
<div class="homeSectionsContainer"></div>
<div class="tabContent pageTabContent" id="homeTab" data-index="0"><div class="sections"></div></div>
<button class="emby-tab-button-active" data-index="0">Início</button>
<pre id="result"></pre>
<script>
${sessionOrder}
window.MediaBarConfig = ${JSON.stringify(configFor(name))};
const allItems = ${JSON.stringify(items)};
const normalizeId = (id) => String(id).replace(/-/g, "").toLowerCase();
const noLogo = new Set(${JSON.stringify(noLogoIds)}.map(normalizeId));
const missing = new Set(${JSON.stringify(missingIds)}.map(normalizeId));
const withLogos = (items) => items
  .filter((item) => !missing.has(normalizeId(item.Id)))
  .map((item) => noLogo.has(normalizeId(item.Id))
    ? { ...item, ImageTags: { ...item.ImageTags, Logo: undefined } }
    : item);
const json = (obj) => new Response(JSON.stringify(obj), {
  status: 200,
  headers: { "content-type": "application/json" },
});
window.ApiClient = {
  isLoggedIn: () => true,
  accessToken: () => "token",
  getCurrentUserId: () => "user",
  serverAddress: () => location.origin,
  appName: () => "Test",
  appVersion: () => "1.0",
  deviceName: () => "Chrome",
  deviceId: () => "device",
  serverId: () => "server",
  getCurrentLocale: () => "en-us",
  getUrl: (p) => location.origin + "/" + p,
  getJSON: async (url) => (await fetch(url)).json(),
};
window.__trending = ${JSON.stringify(trending)};
window.__trendingMode = ${JSON.stringify(trendingMode)};
window.__listText = ${JSON.stringify(listText)};
window.__badTrendingUrl = null;
window.fetch = async (input) => {
  const url = typeof input === "string" ? input : input.url;
  if (url.includes("/MediaBar/Trending") && !url.includes("/MediaBarPlus/Trending")) {
    window.__badTrendingUrl = url;
    return new Response("", { status: 404 });
  }
  if (url.includes("/MediaBarPlus/Trending")) {
    if (window.__trendingMode === "error") return new Response("", { status: 500 });
    if (window.__trendingMode === "404") return new Response("", { status: 404 });
    return json(window.__trending);
  }
  if (url.includes("/web/avatars/list.txt")) {
    if (window.__listText === null) return new Response("", { status: 404 });
    return new Response(window.__listText, { status: 200 });
  }
  if (url.includes("/Views")) return json({ Items: [] });
  if (url.includes("/Items")) {
    const parsed = new URL(url, location.origin);
    const ids = parsed.searchParams.get("Ids");
    if (ids) {
      const wanted = new Set(ids.split(",").map(normalizeId));
      return json({
        Items: withLogos(
          allItems.filter((item) => wanted.has(normalizeId(item.Id))),
        ),
      });
    }
    return json({ Items: withLogos(allItems) });
  }
  return new Response("", { status: 404 });
};
location.hash = "#/home.html";
window.__scenario = ${JSON.stringify(name)};
</script>
<script src="/slideshowpure.js"></script>
<script>
(async () => {
  const S = window.slideshowPure;
  const resultEl = document.getElementById("result");
  const write = (ok, detail) => {
    const payload = JSON.stringify({ ok, detail });
    resultEl.textContent = btoa(unescape(encodeURIComponent(payload)));
  };
  const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
  const waitFor = async (fn, timeout, label) => {
    const started = Date.now();
    while (Date.now() - started < timeout) {
      try {
        if (fn()) return true;
      } catch (error) {
        // A pagina ainda pode estar montando; tenta de novo.
      }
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
  assert.deepEqual = (actual, expected, message) => {
    const a = JSON.stringify(actual);
    const b = JSON.stringify(expected);
    if (a !== b) {
      throw new Error(message || a + " !== " + b);
    }
  };
  const ready = async () => {
    const S = window.slideshowPure;
    await waitFor(
      () =>
        S &&
        S.STATE.slideshow.hasInitialized &&
        S.STATE.slideshow.totalItems > 0,
      10000,
      "inicializacao",
    );
    await waitFor(
      () => document.querySelector(".slide.active"),
      6000,
      "primeiro slide",
    );
    await waitFor(
      () => !S.STATE.slideshow.transition.active,
      4000,
      "fim da transicao",
    );
    return S;
  };
  const [ID1, ID2, ID3, ID4, ID5, ID6] = ${JSON.stringify(IDS)};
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
    if (window.__badTrendingUrl) {
      throw new Error("rota antiga do em alta: " + window.__badTrendingUrl);
    }
  } catch (error) {
    write(false, { error: String(error), stack: error && error.stack });
  }
})();
</script>
</body>
</html>`;
};

async function runScenario(name) {
  const page = html(name);

  const server = http.createServer(async (req, res) => {
    const url = new URL(req.url, "http://localhost");
    if (url.pathname === "/" || url.pathname === "/index.html") {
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
        "--virtual-time-budget=20000",
        "--dump-dom",
        url,
      ],
      { timeout: 60000, maxBuffer: 30 * 1024 * 1024 },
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
