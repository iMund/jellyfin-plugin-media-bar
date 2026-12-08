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
  Id: "aaaaaaaa-bbbb-cccc-dddd-000000000002",
  Name: "Fundo de teste",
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
<title>fundo</title></head>
<body>
<div id="reactRoot">
  <div class="backdropContainer">
    <div class="backdropImage" data-url="jellyfin-1"></div>
    <div class="backdropImage" data-url="jellyfin-2"></div>
  </div>
  <div class="backgroundContainer withBackdrop"></div>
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
  ImageSvgs: {}
};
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
location.hash = "#/home.html";
window.__scenario = new URLSearchParams(location.search).get("s") || "home";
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
  const waitFor = async (fn, timeout, label) => {
    const started = Date.now();
    while (Date.now() - started < timeout) {
      try { if (fn()) return; } catch (error) {}
      await wait(20);
    }
    throw new Error("timeout: " + label);
  };

  const mountSlide = () => {
    const parts = S.SlideCreator.createSlideElement(
      ${JSON.stringify(ITEM)},
      "Movie",
    );
    const container = S.SlideUtils.getOrCreateSlidesContainer();
    S.STATE.jellyfinData.serverAddress = location.origin;
    S.STATE.slideshow.loadedItems[${JSON.stringify(ITEM.Id)}] = ${JSON.stringify(ITEM)};
    S.STATE.slideshow.itemIds = [${JSON.stringify(ITEM.Id)}];
    S.STATE.slideshow.totalItems = 1;
    S.STATE.slideshow.currentSlideIndex = 0;
    const build = {
      itemId: ${JSON.stringify(ITEM.Id)},
      slide: parts.slide,
      complete: true,
    };
    S.SlideshowManager.activateSlide(build, 0, container);
    container.appendChild(parts.slide);
    S.CONFIG.syncPageBackdrop = true;
    return parts.slide;
  };

  const update = () => S.PageBackdrop.update(${JSON.stringify(ITEM.Id)});

  const assertJellyfinLayersIntact = () => {
    const layers = document.querySelectorAll(
      ".backdropContainer > .backdropImage",
    );
    assert.equal(layers.length, 2, "camadas do Jellyfin mudaram");
    assert.equal(layers[0].getAttribute("data-url"), "jellyfin-1");
    assert.equal(layers[1].getAttribute("data-url"), "jellyfin-2");
  };

  try {
    const scenario = window.__scenario;
    const slide = mountSlide();

    if (scenario === "home") {
      slide.querySelector(".backdrop").style.objectPosition = "20% 16%";
      update();
      await waitFor(
        () =>
          document.body.classList.contains("mediabar-page-backdrop-active"),
        2000,
        "classe do body",
      );

      const container = document.getElementById("slides-container");
      const fill = container.querySelector(
        ":scope > .slideshow-page-backdrop-fill",
      );
      const layer = document.querySelector(
        ".backgroundContainer > .slideshow-page-backdrop",
      );

      assert(fill, "fill ausente");
      assert(layer, "camada fixa ausente");
      assert.equal(fill, container.firstElementChild, "fill nao e o primeiro");
      assert.equal(
        fill.style.backgroundPosition,
        "20% 16%",
        "recorte da fill",
      );
      assert(
        fill.style.backgroundImage.includes("Backdrop"),
        "imagem da fill",
      );
      assert(fill.classList.contains("animate"), "zoom da fill");
      assert.equal(
        fill.style.animationDuration,
        "5500ms",
        "duracao da fill",
      );
      assert.equal(
        layer.style.opacity,
        "1",
        "opacidade com backdrop do Jellyfin",
      );
      assert(
        layer.style.backgroundImage.includes("Backdrop"),
        "imagem da camada fixa",
      );
      assert.equal(
        document.querySelectorAll(
          ".backdropContainer .slideshow-page-backdrop",
        ).length,
        0,
        "camada do plugin dentro do Jellyfin",
      );
      assertJellyfinLayersIntact();
      assert.equal(
        document.querySelector(".backgroundContainer").classList.contains(
          "withBackdrop",
        ),
        true,
        "classe do Jellyfin foi alterada",
      );
      assert.equal(
        getComputedStyle(document.querySelector(".backgroundContainer"))
          .opacity,
        "1",
        "opacidade final",
      );
      const fillMask = getComputedStyle(fill).maskImage;
      const slideMask = getComputedStyle(
        slide.querySelector(".backdrop-container"),
      ).maskImage;
      assert.equal(fillMask, slideMask, "mascara da fill");
      write(true, {});
      return;
    }

    if (scenario === "leave") {
      update();
      await waitFor(
        () => document.querySelector(".slideshow-page-backdrop"),
        2000,
        "camada criada",
      );
      await waitFor(
        () =>
          document.body.classList.contains("mediabar-page-backdrop-active"),
        2000,
        "classe do body",
      );

      location.hash = "#/details";
      S.PageBackdrop.update(${JSON.stringify(ITEM.Id)});
      assert.equal(
        document.querySelector(".slideshow-page-backdrop"),
        null,
        "camada ficou fora da home",
      );
      assert.equal(
        document.querySelector(".slideshow-page-backdrop-fill"),
        null,
        "fill ficou fora da home",
      );
      assert.equal(
        document.body.classList.contains("mediabar-page-backdrop-active"),
        false,
        "classe do body ficou presa",
      );
      assertJellyfinLayersIntact();

      location.hash = "#/home.html";
      update();
      await waitFor(
        () => document.querySelector(".slideshow-page-backdrop"),
        2000,
        "camada voltou",
      );
      assert(
        document.querySelector(".slideshow-page-backdrop-fill"),
        "fill nao voltou",
      );
      assertJellyfinLayersIntact();
      write(true, {});
      return;
    }

    if (scenario === "noJellyfin") {
      document.querySelector(".backdropContainer").innerHTML = "";
      update();
      await waitFor(
        () => document.querySelector(".slideshow-page-backdrop"),
        2000,
        "camada criada",
      );
      const layer = document.querySelector(".slideshow-page-backdrop");
      assert.equal(layer.style.opacity, "0.86", "opacidade sem Jellyfin");
      assert.equal(
        document.querySelectorAll(
          ".backdropContainer .slideshow-page-backdrop",
        ).length,
        0,
        "camada do plugin dentro do Jellyfin",
      );
      assert.equal(
        document.querySelector(".backgroundContainer").classList.contains(
          "withBackdrop",
        ),
        true,
        "classe do Jellyfin foi alterada",
      );
      write(true, {});
      return;
    }

    if (scenario === "syncOff") {
      S.CONFIG.syncPageBackdrop = false;
      update();
      assert.equal(
        document.querySelector(".slideshow-page-backdrop"),
        null,
        "camada com sync desligado",
      );
      assert.equal(
        document.querySelector(".slideshow-page-backdrop-fill"),
        null,
        "fill com sync desligado",
      );
      assertJellyfinLayersIntact();
      write(true, {});
      return;
    }

    if (scenario === "runtime") {
      update();
      await waitFor(
        () => document.querySelector(".slideshow-page-backdrop"),
        2000,
        "camada criada",
      );
      S.setConfig({ syncPageBackdrop: false });
      assert.equal(
        document.querySelector(".slideshow-page-backdrop"),
        null,
        "desligar nao limpou",
      );
      assert.equal(
        document.querySelector(".slideshow-page-backdrop-fill"),
        null,
        "desligar nao limpou a fill",
      );
      assertJellyfinLayersIntact();

      S.setConfig({ syncPageBackdrop: true });
      await waitFor(
        () => document.querySelector(".slideshow-page-backdrop"),
        2000,
        "ligar nao pintou",
      );
      await waitFor(
        () => document.querySelector(".slideshow-page-backdrop-fill"),
        2000,
        "ligar nao devolveu a fill",
      );
      assert(
        document
          .querySelector(".slideshow-page-backdrop-fill")
          .style.backgroundImage.includes("Backdrop"),
        "fill voltou sem imagem",
      );
      assertJellyfinLayersIntact();
      write(true, {});
      return;
    }

    if (scenario === "jellyfinClears") {
      update();
      await waitFor(
        () => document.querySelector(".slideshow-page-backdrop"),
        2000,
        "camada criada",
      );
      document.querySelector(".backdropContainer").innerHTML = "";
      await wait(60);
      assert(
        document.querySelector(".slideshow-page-backdrop"),
        "camada sumiu junto com o Jellyfin",
      );
      assert(
        document.querySelector(".slideshow-page-backdrop-fill"),
        "fill sumiu junto com o Jellyfin",
      );

      const background = document.querySelector(".backgroundContainer");
      const replacement = document.createElement("div");
      replacement.className = "backgroundContainer withBackdrop";
      background.replaceWith(replacement);
      await waitFor(
        () => replacement.querySelector(".slideshow-page-backdrop"),
        3000,
        "camada recriada",
      );
      write(true, {});
      return;
    }

    if (scenario === "trailer") {
      update();
      await waitFor(
        () => document.querySelector(".slideshow-page-backdrop-fill"),
        2000,
        "fill criada",
      );
      const backdrop = slide.querySelector(".backdrop");
      backdrop.classList.add("with-video");
      S.PageBackdrop.repair();
      const fill = document.querySelector(".slideshow-page-backdrop-fill");
      assert(fill.classList.contains("with-video"), "fill sem with-video");
      assert(
        getComputedStyle(fill).transition.includes("width"),
        "fill sem transicao de largura",
      );
      await waitFor(
        () =>
          parseFloat(getComputedStyle(fill).width) <
          parseFloat(getComputedStyle(fill.parentElement).width),
        2500,
        "largura de 40%",
      );
      assert(
        getComputedStyle(fill).maskImage.includes("linear-gradient"),
        "mascara lateral da fill",
      );
      write(true, {});
      return;
    }

    if (scenario === "pause") {
      update();
      await waitFor(
        () => document.querySelector(".slideshow-page-backdrop-fill"),
        2000,
        "fill criada",
      );
      const container = document.getElementById("slides-container");
      const fill = document.querySelector(".slideshow-page-backdrop-fill");
      const backdrop = slide.querySelector(".backdrop");

      S.SlideshowManager.initHoverPause();
      container.dispatchEvent(
        new PointerEvent("pointerenter", { pointerType: "mouse" }),
      );
      assert.equal(S.STATE.slideshow.hoverHeld, true, "hover nao entrou");
      assert(
        container.classList.contains("animations-paused"),
        "hover nao pausou",
      );
      assert.equal(
        getComputedStyle(fill).animationPlayState,
        "paused",
        "fill nao pausou no hover",
      );
      assert.equal(
        getComputedStyle(backdrop).animationPlayState,
        "paused",
        "zoom nao pausou no hover",
      );

      container.dispatchEvent(
        new PointerEvent("pointerleave", { pointerType: "mouse" }),
      );
      assert(
        !container.classList.contains("animations-paused"),
        "hover nao retomou",
      );
      assert.equal(
        getComputedStyle(fill).animationPlayState,
        "running",
        "fill nao retomou no hover",
      );

      S.settings.isOpen = true;
      S.SlideshowManager.syncAutoAdvance();
      assert(
        container.classList.contains("animations-paused"),
        "painel nao pausou",
      );
      S.settings.isOpen = false;
      S.SlideshowManager.syncAutoAdvance();
      assert(
        !container.classList.contains("animations-paused"),
        "painel nao retomou",
      );

      S.STATE.slideshow.trailer.status = "playing";
      S.SlideshowManager.syncAutoAdvance();
      assert(
        container.classList.contains("animations-paused"),
        "trailer nao pausou",
      );
      S.STATE.slideshow.trailer.status = "idle";
      S.SlideshowManager.syncAutoAdvance();
      assert(
        !container.classList.contains("animations-paused"),
        "trailer nao retomou",
      );

      Object.defineProperty(document, "hidden", {
        value: true,
        configurable: true,
      });
      S.SlideshowManager.syncAutoAdvance();
      assert(
        container.classList.contains("animations-paused"),
        "aba escondida nao pausou",
      );
      Object.defineProperty(document, "hidden", {
        value: false,
        configurable: true,
      });
      S.SlideshowManager.syncAutoAdvance();
      assert(
        !container.classList.contains("animations-paused"),
        "aba visivel nao retomou",
      );

      assertJellyfinLayersIntact();
      write(true, {});
      return;
    }

    if (scenario === "broken") {
      S.STATE.jellyfinData.serverAddress = "http://broken";
      update();
      await wait(80);
      assert.equal(
        document.querySelector(".slideshow-page-backdrop"),
        null,
        "camada ficou com imagem quebrada",
      );
      assert.equal(
        document.querySelector(".slideshow-page-backdrop-fill"),
        null,
        "fill ficou com imagem quebrada",
      );
      assert.equal(
        document.body.classList.contains("mediabar-page-backdrop-active"),
        false,
        "classe do body ficou presa",
      );
      assertJellyfinLayersIntact();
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

async function runScenario(name) {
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
        "--virtual-time-budget=15000",
        "--dump-dom",
        `http://127.0.0.1:${port}/?s=${encodeURIComponent(name)}`,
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

for (const name of [
  "home",
  "leave",
  "noJellyfin",
  "syncOff",
  "runtime",
  "jellyfinClears",
  "trailer",
  "pause",
  "broken",
]) {
  test(`fundo ${name}`, async () => {
    const result = await runScenario(name);
    assert.equal(result.ok, true, JSON.stringify(result.detail, null, 2));
  });
}
