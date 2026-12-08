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
const MOBILE_UA =
  "Mozilla/5.0 (Linux; Android 14; Pixel 8) AppleWebKit/537.36 " +
  "(KHTML, like Gecko) Chrome/131.0.0.0 Mobile Safari/537.36";

const ITEM = {
  Id: "aaaaaaaa-bbbb-cccc-dddd-000000000077",
  Name: "Play no celular",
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
<html lang="pt-BR" class="layout-mobile"><head><meta charset="utf-8">
<title>play no celular</title></head>
<body>
<pre id="result"></pre>
<script>
window.MediaBarConfig = {
  Enabled: "Disabled",
  EnableTrailers: false,
  ShuffleInterval: 5000,
  FadeTransitionDuration: 500,
  SlideAnimationEnabled: false,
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
window.__scenario = new URLSearchParams(location.search).get("s") || "play";
window.__calls = [];
window.__shown = null;
window.__playbackInfo = null;
window.Emby = {
  Page: {
    show: (url) => {
      window.__shown = url;
    },
  },
};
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
    if (actual !== expected) {
      throw new Error(message || actual + " !== " + expected);
    }
  };
  const wait = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
  const waitFor = async (fn, timeout, label) => {
    const started = Date.now();
    while (Date.now() - started < timeout) {
      try {
        const value = fn();
        if (value) return value;
      } catch (error) {}
      await wait(20);
    }
    throw new Error("timeout: " + label);
  };

  const mountSlide = () => {
    const parts = S.SlideCreator.createSlideElement(
      ${JSON.stringify(ITEM)},
      "Movie",
    );
    assert(parts, "slide nao foi criado");
    const container = S.SlideUtils.getOrCreateSlidesContainer();
    S.STATE.jellyfinData.serverAddress = location.origin;
    S.STATE.jellyfinData.serverId = "servidor-teste";
    S.STATE.jellyfinData.deviceId = "aparelho-teste";
    S.STATE.jellyfinData.accessToken = "token-teste";
    S.STATE.jellyfinData.appName = "Jellyfin Web";
    S.STATE.jellyfinData.deviceName = "Celular";
    S.STATE.jellyfinData.appVersion = "1.0.0";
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
    return parts.slide;
  };

  const installFakeManager = ({ reject = false } = {}) => {
    const manager = {
      play(options) {
        window.__calls.push({ kind: "play", options });
        fetch(
          "/Items/" +
            encodeURIComponent(options.items[0].Id) +
            "/PlaybackInfo",
          { method: "POST" },
        )
          .then((response) => {
            window.__playbackInfo = {
              status: response.status,
              aviso: response.headers.get("X-JellyPix-Aviso"),
            };
          })
          .catch((error) => {
            window.__playbackInfo = { error: String(error) };
          });
        return reject
          ? Promise.reject(new Error("403 do JellyPix"))
          : Promise.resolve();
      },
      getPlayerInfo() {
        return { name: "fake" };
      },
      getCurrentPlayer() {
        return { name: "fake" };
      },
      queueNext() {
        return Promise.resolve();
      },
    };

    const require = (id) => (window.__modules[id] ? { f: manager } : undefined);
    require.m = {
      68221: function (e, t, n) {
        /* playbackManager getCurrentPlayer queueNext */
      },
    };
    window.__modules = { 68221: require.m[68221] };
    self.webpackChunk = [];
    self.webpackChunk.push = (data) => {
      const callback = data[2];
      if (typeof callback === "function") callback(require);
      return 0;
    };
    return manager;
  };

  try {
    const scenario = window.__scenario;
    const slide = mountSlide();
    const playButton = slide.querySelector(".play-button");
    const detailButton = slide.querySelector(".detail-button");
    const favoriteButton = slide.querySelector(".favorite-button");
    assert(playButton, "botao Play ausente");
    assert(detailButton, "botao de detalhes ausente");
    assert(favoriteButton, "botao de favorito ausente");

    if (scenario === "play") {
      installFakeManager();
      playButton.click();

      assert.equal(
        window.__calls.length,
        1,
        "play fora do mesmo toque",
      );
      const call = window.__calls[0];
      assert.equal(call.options.items.length, 1, "itens do play");
      assert.equal(
        call.options.items[0].Id,
        ${JSON.stringify(ITEM.Id)},
        "item do play",
      );

      const info = await waitFor(
        () => window.__playbackInfo,
        4000,
        "PlaybackInfo",
      );
      assert.equal(info.status, 403, "status do PlaybackInfo");
      assert.equal(info.aviso, "telas", "aviso do JellyPix");
      write(true, {});
      return;
    }

    if (scenario === "noPlayer") {
      playButton.click();
      const shown = await waitFor(
        () => window.__shown,
        4000,
        "fallback para a pagina do item",
      );
      assert(
        shown.includes("/details?id=" + ${JSON.stringify(ITEM.Id)}),
        "fallback abriu " + shown,
      );
      assert.equal(window.__calls.length, 0, "play sem player");
      write(true, {});
      return;
    }

    if (scenario === "rejected") {
      installFakeManager({ reject: true });
      playButton.click();
      const shown = await waitFor(
        () => window.__shown,
        4000,
        "fallback depois da rejeicao",
      );
      assert(
        shown.includes("/details?id=" + ${JSON.stringify(ITEM.Id)}),
        "fallback abriu " + shown,
      );
      write(true, {});
      return;
    }

    if (scenario === "noManager") {
      // Runtime do webpack existe e a fabrica antiga continua la, mas o
      // export perdeu o playbackManager (versao nova do web).
      const require = () => ({ f: {} });
      require.m = {
        68221: function (e, t, n) {
          /* playbackManager getCurrentPlayer queueNext */
        },
      };
      self.webpackChunk = [];
      self.webpackChunk.push = (data) => {
        data[2](require);
        return 0;
      };

      playButton.click();
      const shown = await waitFor(
        () => window.__shown,
        4000,
        "fallback com manager ausente",
      );
      assert(
        shown.includes("/details?id=" + ${JSON.stringify(ITEM.Id)}),
        "fallback abriu " + shown,
      );
      assert.equal(window.__calls.length, 0, "play com manager ausente");
      write(true, {});
      return;
    }

    if (scenario === "details") {
      detailButton.click();
      const shown = await waitFor(
        () => window.__shown,
        4000,
        "pagina do item",
      );
      assert(
        shown.includes("/details?id=" + ${JSON.stringify(ITEM.Id)}),
        "detalhes abriu " + shown,
      );
      write(true, {});
      return;
    }

    if (scenario === "favorite") {
      favoriteButton.click();
      await waitFor(
        () => favoriteButton.classList.contains("favorited"),
        4000,
        "coracao marcado",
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

async function runScenario(name) {
  const requests = [];

  const server = http.createServer(async (req, res) => {
    const url = new URL(req.url, "http://localhost");
    requests.push(`${req.method} ${url.pathname}`);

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
    if (url.pathname === "/Sessions") {
      res.writeHead(200, { "content-type": "application/json" });
      res.end(JSON.stringify([{ Id: "sessao-antiga", DeviceId: "outro" }]));
      return;
    }
    if (url.pathname.startsWith("/Sessions/")) {
      res.writeHead(204);
      res.end();
      return;
    }
    if (url.pathname.startsWith("/Items/") && url.pathname.endsWith("/PlaybackInfo")) {
      res.writeHead(403, {
        "content-type": "application/json",
        "X-JellyPix-Aviso": "telas",
      });
      res.end("{}");
      return;
    }
    if (url.pathname.startsWith("/UserFavoriteItems/")) {
      res.writeHead(200, { "content-type": "application/json" });
      res.end("{}");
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
        "--window-size=390,844",
        "--force-device-scale-factor=1",
        `--user-agent=${MOBILE_UA}`,
        "--virtual-time-budget=15000",
        "--dump-dom",
        `http://127.0.0.1:${port}/?s=${encodeURIComponent(name)}`,
      ],
      { timeout: 45000, maxBuffer: 30 * 1024 * 1024 },
    );
    const match = stdout.match(/<pre id="result">([\s\S]*?)<\/pre>/);
    assert.ok(match, "pagina nao gravou resultado");
    const result = JSON.parse(
      Buffer.from(match[1].trim(), "base64").toString("utf8"),
    );
    return { result, requests };
  } finally {
    server.close();
  }
}

for (const name of [
  "play",
  "noPlayer",
  "rejected",
  "noManager",
  "details",
  "favorite",
]) {
  test(`play no celular: ${name}`, async () => {
    const { result, requests } = await runScenario(name);
    assert.equal(result.ok, true, JSON.stringify(result.detail, null, 2));
    assert.equal(
      requests.filter((request) => request.includes("/Sessions")).length,
      0,
      "caminho antigo de sessao foi usado: " + requests.join(", "),
    );
  });
}
