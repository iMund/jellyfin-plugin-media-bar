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

const ITEM = {
  Id: "aaaaaaaa-bbbb-cccc-dddd-000000000001",
  Name: "Item de teste",
  Type: "Movie",
  Overview: "Sinopse.",
  Genres: ["Drama"],
  ProductionYear: 2024,
  OfficialRating: "PG-13",
  CommunityRating: 7.5,
  RunTimeTicks: 72000000000,
  ImageTags: { Logo: "logo", Primary: "primary" },
  BackdropImageTags: ["backdrop"],
  UserData: { IsFavorite: false, PlayedPercentage: 0 },
  LocalTrailerCount: 0,
  RemoteTrailers: [],
  MediaSources: [],
};

const html = `<!doctype html>
<html lang="pt-BR"><head><meta charset="utf-8">
<link rel="stylesheet" href="/slideshowpure.css">
<title>zoom</title></head>
<body>
<div id="reactRoot">
  <div class="backdropContainer"></div>
  <div class="backgroundContainer"></div>
</div>
<div class="homeSectionsContainer"></div>
<div class="tabContent pageTabContent" id="homeTab" data-index="0"><div class="sections"></div></div>
<button class="emby-tab-button-active" data-index="0">Início</button>
<pre id="result"></pre>
<script>
window.MediaBarConfig = {
  Enabled: "Disabled",
  EnableTrailers: false,
  ShuffleInterval: 5000,
  FadeTransitionDuration: 500,
  SlideAnimationEnabled: true,
  SyncPageBackdrop: true,
  ImageSvgs: {}
};
window.Image = class {
  set src(value) {
    this._src = value;
    setTimeout(() => this.onload && this.onload(), 0);
  }
  get src() { return this._src; }
};
location.hash = "#/home.html";
window.__scenario = new URLSearchParams(location.search).get("s") || "default";
</script>
<script src="/slideshowpure.js"></script>
<script>
(async () => {
  const S = window.slideshowPure;
  const write = (ok, detail) => {
    document.getElementById("result").textContent = btoa(
      unescape(encodeURIComponent(JSON.stringify({ ok, detail })))
    );
  };
  const assert = (value, message) => {
    if (!value) throw new Error(message || "assert");
  };
  assert.equal = (actual, expected, message) => {
    if (actual !== expected) throw new Error(message || actual + " !== " + expected);
  };
  const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

  try {
    const scenario = window.__scenario;
    S.STATE.jellyfinData.serverAddress = location.origin;
    S.STATE.slideshow.loadedItems[${JSON.stringify(ITEM.Id)}] = ${JSON.stringify(ITEM)};
    S.STATE.slideshow.itemIds = [${JSON.stringify(ITEM.Id)}];
    S.STATE.slideshow.totalItems = 1;
    S.STATE.slideshow.currentSlideIndex = 0;

    const activate = () => {
      const parts = S.SlideCreator.createSlideElement(
        ${JSON.stringify(ITEM)},
        "Movie",
      );
      const container = S.SlideUtils.getOrCreateSlidesContainer();
      container.appendChild(parts.slide);
      const build = { itemId: ${JSON.stringify(ITEM.Id)}, slide: parts.slide, complete: true };
      S.SlideshowManager.activateSlide(build, 0, container);
      return { parts, container, build };
    };

    if (scenario === "default") {
      const maxWidth = S.SlideCreator.backdropMaxWidth();
      assert.equal(
        maxWidth,
        1565,
        "maxWidth DPR 1 (" +
          window.innerWidth +
          "x" +
          window.innerHeight +
          " dpr " +
          window.devicePixelRatio +
          ") = " +
          maxWidth,
      );
      const { parts, container } = activate();
      const img = parts.slide.querySelector("img.backdrop");
      const media = parts.slide.querySelector(".backdrop-media");
      assert(img, "imagem do backdrop");
      assert(media, "wrapper do backdrop");
      assert.equal(img.parentElement, media, "imagem fora do wrapper");
      assert.equal(
        getComputedStyle(media).position,
        "absolute",
        "wrapper sem position",
      );
      assert.equal(
        getComputedStyle(media).inset,
        "0px",
        "wrapper nao preenche",
      );
      assert.equal(
        getComputedStyle(img).willChange,
        "transform",
        "will-change do zoom",
      );
      assert.equal(
        getComputedStyle(media).willChange.includes("filter"),
        true,
        "will-change do filtro",
      );
      assert.equal(
        getComputedStyle(img).animationName,
        "kenBurnsZoomIn",
        "animacao do zoom",
      );
      assert.equal(
        getComputedStyle(img).animationDuration,
        "5.5s",
        "duracao do zoom",
      );
      assert.equal(
        getComputedStyle(media).animationName,
        "frostedGlass",
        "filtro no wrapper",
      );
      assert.equal(
        getComputedStyle(media).animationDuration,
        "1.2s",
        "filtro curto",
      );
      const fill = container.querySelector(".slideshow-page-backdrop-fill");
      assert(fill, "fill do fundo ausente");
      assert.equal(fill.style.animationDuration, "5500ms", "duracao da fill");
      assert.equal(
        getComputedStyle(fill).animationName,
        "kenBurnsZoomIn",
        "animacao da fill",
      );
      assert.equal(
        getComputedStyle(fill).willChange,
        "transform",
        "will-change da fill",
      );
      assert(
        img.getAttribute("src").includes("maxWidth=1565"),
        "imagem sem maxWidth",
      );
      assert(
        fill.style.backgroundImage.includes("maxWidth=1565"),
        "fill sem maxWidth",
      );
      const layer = document.querySelector(
        ".backgroundContainer .slideshow-page-backdrop",
      );
      assert(layer, "camada fixa ausente");
      await wait(30);
      assert(
        document.body.classList.contains("mediabar-page-backdrop-active"),
        "classe do body ausente",
      );
      write(true, { maxWidth: 1565 });
      return;
    }

    if (scenario === "dpr2") {
      Object.defineProperty(window, "devicePixelRatio", {
        value: 2,
        configurable: true,
      });
      const maxWidth = S.SlideCreator.backdropMaxWidth();
      assert.equal(
        maxWidth,
        3129,
        "maxWidth DPR 2 (" +
          window.innerWidth +
          "x" +
          window.innerHeight +
          " dpr " +
          window.devicePixelRatio +
          ") = " +
          maxWidth,
      );
      write(true, { maxWidth: 3129 });
      return;
    }

    if (scenario === "pause") {
      const { container } = activate();
      S.STATE.slideshow.isPaused = true;
      S.SlideshowManager.setProgressRunning(false);
      assert(
        container.classList.contains("animations-paused"),
        "classe de pausa ausente",
      );
      const img = container.querySelector("img.backdrop");
      const media = container.querySelector(".backdrop-media");
      assert.equal(
        getComputedStyle(img).animationPlayState,
        "paused",
        "zoom nao pausou",
      );
      assert.equal(
        getComputedStyle(media).animationPlayState,
        "paused",
        "filtro nao pausou",
      );
      S.STATE.slideshow.isPaused = false;
      S.SlideshowManager.setProgressRunning(true);
      assert(
        !container.classList.contains("animations-paused"),
        "classe de pausa ficou presa",
      );
      write(true, {});
      return;
    }

    if (scenario === "slow") {
      S.CONFIG.shuffleInterval = 7000;
      const { container } = activate();
      const img = container.querySelector("img.backdrop");
      const fill = container.querySelector(".slideshow-page-backdrop-fill");
      assert.equal(
        getComputedStyle(img).animationDuration,
        "7.5s",
        "duracao 7,5 s",
      );
      assert.equal(
        fill.style.animationDuration,
        "7500ms",
        "duracao da fill 7,5 s",
      );
      write(true, {});
      return;
    }

    if (scenario === "runtime") {
      const { container } = activate();
      S.CONFIG.slideAnimationEnabled = false;
      S.SlideshowManager.applyAnimationPreference();
      const img = container.querySelector("img.backdrop");
      const media = container.querySelector(".backdrop-media");
      assert(!img.classList.contains("animate"), "zoom continuou ligado");
      assert(!media.classList.contains("animate"), "filtro continuou ligado");
      assert(
        !container
          .querySelector(".slideshow-page-backdrop-fill")
          ?.classList.contains("animate"),
        "fill continuou ligada",
      );
      write(true, {});
      return;
    }

    if (scenario === "reduced") {
      const { container } = activate();
      const img = container.querySelector("img.backdrop");
      const media = container.querySelector(".backdrop-media");
      const fill = container.querySelector(".slideshow-page-backdrop-fill");
      assert.equal(
        getComputedStyle(img).animationName,
        "none",
        "zoom com reduced motion",
      );
      assert.equal(
        getComputedStyle(media).animationName,
        "none",
        "filtro com reduced motion",
      );
      assert.equal(
        getComputedStyle(fill).animationName,
        "none",
        "fill com reduced motion",
      );
      write(true, {});
      return;
    }

    throw new Error("cenario desconhecido: " + scenario);
  } catch (error) {
    write(false, { error: String(error), stack: error && error.stack });
  }
})();
</script>
</body></html>`;

async function runScenario(name, extraArgs = []) {
  const server = http.createServer(async (req, res) => {
    const url = new URL(req.url, "http://localhost");
    if (url.pathname === "/" || url.pathname === "/index.html") {
      res.writeHead(200, { "content-type": "text/html; charset=utf-8" });
      res.end(html);
      return;
    }
    if (url.pathname === "/slideshowpure.js") {
      res.writeHead(200, { "content-type": "text/javascript" });
      res.end(await readFile(path.join(REPO, "slideshowpure.js")));
      return;
    }
    if (url.pathname === "/slideshowpure.css") {
      res.writeHead(200, { "content-type": "text/css" });
      res.end(await readFile(path.join(REPO, "slideshowpure.css")));
      return;
    }
    res.writeHead(404);
    res.end();
  });

  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  const port = server.address().port;
  try {
    const { stdout } = await run(
      CHROME,
      [
        "--headless=new",
        "--no-sandbox",
        "--disable-gpu",
        "--disable-dev-shm-usage",
        "--window-size=1280,887",
        "--force-device-scale-factor=1",
        "--virtual-time-budget=12000",
        "--dump-dom",
        `http://127.0.0.1:${port}/?s=${encodeURIComponent(name)}`,
        ...extraArgs,
      ],
      { timeout: 45000, maxBuffer: 30 * 1024 * 1024 },
    );
    const match = stdout.match(/<pre id="result">([\s\S]*?)<\/pre>/);
    assert.ok(match, "pagina nao gravou resultado");
    return JSON.parse(
      Buffer.from(match[1].trim(), "base64").toString("utf8"),
    );
  } finally {
    server.close();
  }
}

for (const name of ["default", "dpr2", "pause", "runtime", "slow"]) {
  test(`zoom ${name}`, async () => {
    const result = await runScenario(name);
    assert.equal(result.ok, true, JSON.stringify(result.detail, null, 2));
  });
}

test("zoom reduced motion", async () => {
  const result = await runScenario("reduced", [
    "--force-prefers-reduced-motion",
  ]);
  assert.equal(result.ok, true, JSON.stringify(result.detail, null, 2));
});
