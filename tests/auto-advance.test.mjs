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

const ITEMS = Array.from({ length: 8 }, (_, i) => {
  const n = String(i + 1).padStart(12, "0");
  return {
    Id: `00000000-0000-0000-0000-${n}`,
    Name: `Item ${i + 1}`,
    Type: i % 2 ? "Series" : "Movie",
    Overview: `Sinopse do item ${i + 1}.`,
    Genres: ["Drama", "Aventura"],
    ProductionYear: 2020 + i,
    OfficialRating: "PG-13",
    CommunityRating: 7.5,
    RunTimeTicks: 72000000000,
    ImageTags: { Logo: `logo${i}`, Primary: `primary${i}` },
    BackdropImageTags: [`backdrop${i}`],
    UserData: { IsFavorite: false, PlayedPercentage: 0 },
    LocalTrailerCount: 0,
    RemoteTrailers: [
      {
        Name: "Trailer",
        Url: `https://www.youtube.com/watch?v=video${i + 1}`,
      },
    ],
    MediaSources: [],
  };
});

const PNG = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+/p9sAAAAASUVORK5CYII=",
  "base64",
);

const BASE_CONFIG = {
  ShuffleInterval: 2000,
  FadeTransitionDuration: 500,
  EnableTrailers: false,
  SlideAnimationEnabled: false,
  ShowLoadingScreen: false,
  RetryInterval: 50,
  AuthFastPollIntervalMs: 10,
  LoadingCheckInterval: 20,
  RememberOrderForSession: false,
  MeasureStartup: false,
  PauseOnHover: true,
  TransitionWatchdogMs: 1500,
  TrailerLookupTimeoutMs: 500,
};

const SCENARIOS = {
  "timer existe depois do carregamento": async () => {
    const S = window.slideshowPure;
    assert.ok(S.STATE.slideshow.slideInterval, "slideInterval nulo");
    write(true, { timer: Boolean(S.STATE.slideshow.slideInterval) });
  },

  "avanca sozinho depois do fade": async () => {
    const S = window.slideshowPure;
    const start = S.STATE.slideshow.currentSlideIndex;
    const t0 = Date.now();
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex !== start,
      7000,
      "primeiro avanco",
    );
    const elapsed = Date.now() - t0;
    assert.ok(
      elapsed >= 2200,
      `avancou antes do fim do fade + intervalo: ${elapsed}ms`,
    );
    const afterFirst = S.STATE.slideshow.currentSlideIndex;
    await waitFor(
      () =>
        (S.STATE.slideshow.currentSlideIndex - afterFirst + 8) % 8 >= 2,
      7000,
      "mais dois avancos",
    );
    write(true, {
      start,
      afterFirst,
      end: S.STATE.slideshow.currentSlideIndex,
      elapsed,
    });
  },

  "pausa preserva o restante e retoma": async () => {
    const S = window.slideshowPure;
    await wait(1000);
    document.querySelector(".pause-button").click();
    assert.equal(S.STATE.slideshow.isPaused, true);
    const pausedAt = S.STATE.slideshow.currentSlideIndex;
    await wait(2600);
    assert.equal(
      S.STATE.slideshow.currentSlideIndex,
      pausedAt,
      "avancou durante a pausa",
    );
    const t0 = Date.now();
    document.querySelector(".pause-button").click();
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex !== pausedAt,
      4000,
      "retomada",
    );
    const elapsed = Date.now() - t0;
    assert.ok(elapsed >= 250, `retomou rapido demais: ${elapsed}ms`);
    assert.ok(
      elapsed <= 1900,
      `retomada esperou um periodo cheio: ${elapsed}ms`,
    );
    write(true, { pausedAt, elapsed });
  },

  "hover pausa e saida retoma": async () => {
    const S = window.slideshowPure;
    const container = document.getElementById("slides-container");
    const start = S.STATE.slideshow.currentSlideIndex;
    container.dispatchEvent(
      new PointerEvent("pointerenter", { pointerType: "mouse", bubbles: true }),
    );
    await wait(2600);
    assert.equal(
      S.STATE.slideshow.currentSlideIndex,
      start,
      "avancou com o ponteiro sobre a barra",
    );
    container.dispatchEvent(
      new PointerEvent("pointerleave", { pointerType: "mouse", bubbles: true }),
    );
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex !== start,
      4000,
      "saida do hover",
    );
    write(true, { start, end: S.STATE.slideshow.currentSlideIndex });
  },

  "painel de ajustes pausa e fecha retoma": async () => {
    const S = window.slideshowPure;
    const start = S.STATE.slideshow.currentSlideIndex;
    S.settings.open();
    await wait(2600);
    assert.equal(
      S.STATE.slideshow.currentSlideIndex,
      start,
      "avancou com o painel aberto",
    );
    S.settings.close();
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex !== start,
      4000,
      "fechamento do painel",
    );
    write(true, { start, end: S.STATE.slideshow.currentSlideIndex });
  },

  "aba oculta pausa e volta retoma": async () => {
    const S = window.slideshowPure;
    let hidden = false;
    Object.defineProperty(document, "hidden", {
      configurable: true,
      get: () => hidden,
    });
    const start = S.STATE.slideshow.currentSlideIndex;
    hidden = true;
    document.dispatchEvent(new Event("visibilitychange"));
    await wait(2600);
    assert.equal(
      S.STATE.slideshow.currentSlideIndex,
      start,
      "avancou com a aba oculta",
    );
    hidden = false;
    document.dispatchEvent(new Event("visibilitychange"));
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex !== start,
      4000,
      "volta da aba",
    );
    write(true, { start, end: S.STATE.slideshow.currentSlideIndex });
  },

  "sair da home pausa e voltar retoma": async () => {
    const S = window.slideshowPure;
    const start = S.STATE.slideshow.currentSlideIndex;
    window.location.hash = "#/home2";
    await wait(2600);
    assert.equal(
      S.STATE.slideshow.currentSlideIndex,
      start,
      "avancou fora da home",
    );
    window.location.hash = "#/home.html";
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex !== start,
      5000,
      "volta para a home",
    );
    write(true, { start, end: S.STATE.slideshow.currentSlideIndex });
  },

  "trailer repete PLAYING sem parar o avanco": async () => {
    const S = window.slideshowPure;
    await waitFor(
      () => !S.STATE.slideshow.transition.active,
      3000,
      "fim do fade inicial",
    );
    await waitFor(
      () => S.STATE.slideshow.trailer.status === "playing",
      3000,
      "trailer tocando",
    );
    const session = S.STATE.slideshow.trailer.current;
    const player = session.player;
    const fake = window.__ytPlayers.at(-1);
    const start = S.STATE.slideshow.currentSlideIndex;

    fake.emit(1);
    fake.emit(1);

    assert.equal(
      S.STATE.slideshow.trailer.status,
      "playing",
      "PLAYING repetido mudou o status",
    );
    assert.equal(
      S.STATE.slideshow.trailer.current.player,
      player,
      "PLAYING repetido trocou o player atual",
    );
    assert.equal(fake.destroyed, false, "PLAYING repetido destruiu o player atual");
    assert.equal(fake.plays, 1, "PLAYING repetido tocou de novo");

    await wait(2500);
    assert.equal(
      S.STATE.slideshow.currentSlideIndex,
      start,
      "avancou com o trailer tocando",
    );

    fake.emit(2);
    assert.equal(S.STATE.slideshow.trailer.status, "idle", "PAUSED nao encerrou");
    assert.equal(fake.destroyed, true, "player nao foi destruido ao encerrar");

    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex !== start,
      4000,
      "avanco depois do trailer",
    );
    write(true, { start, end: S.STATE.slideshow.currentSlideIndex });
  },

  "trailer agendado segura o timer durante o atraso": async () => {
    const S = window.slideshowPure;
    await waitFor(
      () => !S.STATE.slideshow.transition.active,
      3000,
      "fim do fade inicial",
    );
    await waitFor(
      () => S.STATE.slideshow.trailer.status === "scheduled",
      2000,
      "trailer agendado",
    );
    const start = S.STATE.slideshow.currentSlideIndex;

    await wait(2500);
    assert.equal(
      S.STATE.slideshow.currentSlideIndex,
      start,
      "timer iniciou durante o atraso do trailer",
    );

    S.settings.open();
    await wait(400);
    S.settings.close();
    await wait(100);
    assert.equal(
      S.STATE.slideshow.trailer.status,
      "scheduled",
      "painel cancelou o trailer agendado",
    );
    assert.equal(
      S.STATE.slideshow.currentSlideIndex,
      start,
      "timer iniciou com o painel",
    );

    await waitFor(
      () => S.STATE.slideshow.trailer.status === "playing",
      3000,
      "trailer tocou depois do atraso",
    );
    const player = window.__ytPlayers.at(-1);
    assert.equal(player.plays, 1, "trailer nao tocou");

    player.emit(0);
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex !== start,
      4000,
      "avanco depois do trailer agendado",
    );
    write(true, { start, end: S.STATE.slideshow.currentSlideIndex });
  },

  "trailer com criacao pendente e cancelado": async () => {
    const S = window.slideshowPure;
    window.__ytReadyDelay = 5000;

    await waitFor(
      () => !S.STATE.slideshow.transition.active,
      3000,
      "fim do fade inicial",
    );

    await waitFor(
      () => S.STATE.slideshow.trailer.status === "creating",
      3000,
      "criacao do player",
    );
    const session = S.STATE.slideshow.trailer.current;
    const fake = window.__ytPlayers.at(-1);
    const start = S.STATE.slideshow.currentSlideIndex;

    S.SlideshowManager.stopTrailer(null);
    assert.equal(S.STATE.slideshow.trailer.status, "idle", "stop nao voltou para idle");
    assert.equal(
      document.querySelectorAll(".video-container [id^='yt-player-']").length,
      0,
      "host parcial ficou no DOM",
    );

    window.__ytReadyDelay = 10;
    await wait(5500);

    assert.notEqual(
      S.STATE.slideshow.trailer.current,
      session,
      "criacao velha reativou a sessao",
    );
    assert.equal(fake.destroyed, true, "criacao velha nao foi destruida");
    assert.equal(session.player, null, "criacao velha virou player atual");
    assert.equal(fake.frame.isConnected, false, "criacao velha deixou host");
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex !== start,
      4000,
      "timer depois da criacao cancelada",
    );
    write(true, { start, end: S.STATE.slideshow.currentSlideIndex });
  },

  "trailer local pendurado aborta e libera a barra": async () => {
    const S = window.slideshowPure;
    await waitFor(
      () => !S.STATE.slideshow.transition.active,
      3000,
      "fim do fade inicial",
    );

    const start = S.STATE.slideshow.currentSlideIndex;
    const itemId = S.STATE.slideshow.itemIds[start];
    S.STATE.slideshow.loadedItems[itemId].LocalTrailerCount = 1;
    S.SlideCreator.discardBuild(S.STATE.slideshow.builds[itemId]);

    S.SlideshowManager.updateCurrentSlide(start);

    await waitFor(
      () => (window.__signals || []).length > 0,
      2000,
      "busca do trailer local",
    );
    const signal = window.__signals.at(-1);

    await waitFor(
      () => !S.STATE.slideshow.transition.active,
      4000,
      "fim do fade depois do aborto",
    );

    assert.equal(signal.aborted, true, "busca pendurada nao foi abortada");
    assert.equal(
      S.STATE.slideshow.currentSlideIndex,
      start,
      "indice mudou sozinho",
    );
    assert.equal(
      S.STATE.slideshow.slideInterval.running,
      true,
      "timer nao voltou depois do aborto",
    );

    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex !== start,
      4000,
      "avanco depois do trailer abortado",
    );
    write(true, { start, end: S.STATE.slideshow.currentSlideIndex });
  },

  "configuracao do servidor vence o localStorage": async () => {
    const S = window.slideshowPure;
    assert.equal(
      S.CONFIG.shuffleInterval,
      2000,
      `localStorage venceu: ${S.CONFIG.shuffleInterval}`,
    );
    write(true, { shuffleInterval: S.CONFIG.shuffleInterval });
  },

  "plugin desabilitado nao inicia": async () => {
    const S = window.slideshowPure;
    await wait(1200);
    assert.equal(
      S.STATE.slideshow.hasInitialized,
      false,
      "iniciou com o plugin desabilitado",
    );
    assert.equal(
      document.getElementById("slides-container"),
      null,
      "criou a barra com o plugin desabilitado",
    );
    assert.equal(
      S.STATE.slideshow.slideInterval,
      null,
      "criou o timer com o plugin desabilitado",
    );
    write(true, {});
  },

  "indice invalido nao deixa a barra travada": async () => {    const S = window.slideshowPure;
    await S.SlideshowManager.updateCurrentSlide(NaN);
    await wait(600);
    const index = S.STATE.slideshow.currentSlideIndex;
    assert.ok(Number.isInteger(index), `indice nao inteiro: ${index}`);
    assert.ok(index >= 0 && index < S.STATE.slideshow.totalItems);
    assert.ok(S.STATE.slideshow.slideInterval, "timer sumiu");
    write(true, { index });
  },

  "transicao pendurada libera o watchdog": async () => {
    const S = window.slideshowPure;
    assert.equal(
      typeof S.SlideCreator.ensureSlide,
      "function",
      "ensureSlide ausente: o desenho novo nao foi implementado",
    );
    await waitFor(
      () => !S.STATE.slideshow.transition.active,
      3000,
      "fim do fade inicial",
    );
    const original = S.SlideCreator.ensureSlide;
    S.SlideCreator.ensureSlide = (itemId, guard) => ({
      id: "fake-hang",
      itemId,
      generation: guard?.generation,
      epoch: guard?.epoch,
      promise: new Promise(() => {}),
      slide: null,
      trailerContainer: null,
      trailer: null,
      complete: false,
      discarded: false,
      controller: null,
    });
    const start = S.STATE.slideshow.currentSlideIndex;
    S.nextSlide();
    await waitFor(
      () => S.STATE.slideshow.currentSlideIndex !== start,
      S.CONFIG.transitionWatchdogMs + 2500,
      "watchdog",
    );
    S.SlideCreator.ensureSlide = original;
    assert.ok(S.STATE.slideshow.slideInterval, "timer sumiu depois do watchdog");
    write(true, { start, end: S.STATE.slideshow.currentSlideIndex });
  },
};

const SCENARIO_CONFIG = {
  "plugin desabilitado nao inicia": {
    Enabled: "Disabled",
  },
  "trailer repete PLAYING sem parar o avanco": {
    EnableTrailers: true,
    TrailerStartDelayMs: 0,
    TrailerPlaybackWatchdogMs: 1000,
  },
  "trailer agendado segura o timer durante o atraso": {
    EnableTrailers: true,
    TrailerStartDelayMs: 3500,
  },
  "trailer com criacao pendente e cancelado": {
    EnableTrailers: true,
    TrailerStartDelayMs: 0,
    TrailerCreateTimeoutMs: 5000,
  },
  "trailer local pendurado aborta e libera a barra": {
    EnableTrailers: true,
    PreferLocalTrailers: true,
    TrailerStartDelayMs: 0,
    TrailerLookupTimeoutMs: 3000,
    RequestTimeoutMs: 60000,
  },
};

const configFor = (name) => ({
  ...BASE_CONFIG,
  ...(SCENARIO_CONFIG[name] || {}),
});

const html = (scenario) => `<!doctype html>
<html lang="pt-BR"><head><meta charset="utf-8"><title>teste</title></head>
<body>
<div class="page"></div>
<div class="homeSectionsContainer"></div>
<div class="tabContent pageTabContent" id="homeTab" data-index="0"><div class="sections"></div></div>
<button class="emby-tab-button-active" data-index="0">Início</button>
<pre id="result"></pre>
<script>
localStorage.setItem("mediabar.config", JSON.stringify({ __v: 1, shuffleInterval: 3000 }));
window.MediaBarConfig = ${JSON.stringify(configFor(scenario))};
window.__ytPlayers = [];
window.__ytReadyDelay = 10;
class FakeYTPlayer {
  constructor(id, options) {
    this.id = id;
    this.options = options;
    this.destroyed = false;
    this.state = 0;
    this.plays = 0;
    window.__ytPlayers.push(this);
    const host = document.getElementById(id);
    this.frame = document.createElement("div");
    this.frame.id = id;
    if (host) host.replaceWith(this.frame);
    setTimeout(() => {
      if (!this.destroyed) this.emitReady();
    }, window.__ytReadyDelay);
  }
  emitReady() {
    this.options.events.onReady?.({ target: this });
  }
  emit(data) {
    if (!this.destroyed) this.options.events.onStateChange?.({ data, target: this });
  }
  emitError() {
    if (!this.destroyed) this.options.events.onError?.({ data: 5, target: this });
  }
  playVideo() {
    if (this.destroyed) return;
    this.plays += 1;
    this.state = 1;
    this.emit(1);
  }
  pauseVideo() { this.state = 2; this.emit(2); }
  stopVideo() { this.state = 0; }
  destroy() {
    this.destroyed = true;
    this.frame?.remove();
  }
  mute() {}
  unMute() {}
  setVolume() {}
  seekTo() {}
  unloadModule() {}
}
window.YT = {
  Player: FakeYTPlayer,
  PlayerState: { ENDED: 0, PLAYING: 1, PAUSED: 2, CUED: 5 },
};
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
const items = ${JSON.stringify(ITEMS)};
const json = (obj) => new Response(JSON.stringify(obj), {
  status: 200,
  headers: { "content-type": "application/json" },
});
window.fetch = async (input, init = {}) => {
  const url = typeof input === "string" ? input : input.url;
  if (url.includes("/web/avatars/list.txt")) return new Response("", { status: 404 });
  if (url.includes("/LocalTrailers")) {
    window.__signals = window.__signals || [];
    window.__signals.push(init.signal);
    return new Promise((resolve, reject) => {
      init.signal?.addEventListener("abort", () => {
        const error = new Error("aborted");
        error.name = "AbortError";
        reject(error);
      });
    });
  }
  if (url.includes("/Views")) return json({ Items: [] });
  if (url.includes("/Items")) return json({ Items: items });
  return new Response("", { status: 404 });
};
location.hash = "#/home.html";
window.__scenario = ${JSON.stringify(scenario)};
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
  assert.notEqual = (actual, expected, message) => {
    if (actual === expected) {
      throw new Error(message || "valores iguais");
    }
  };
  const scenarios = {
    ${Object.entries(SCENARIOS).map(([name, fn]) => `${JSON.stringify(name)}: ${fn.toString()}`).join(",\n")}
  };
  try {
    const scenario = window.__scenario;
    if (!Object.hasOwn(scenarios, scenario)) {
      throw new Error("cenario desconhecido: " + scenario);
    }
    if (scenario !== "plugin desabilitado nao inicia") {
      await waitFor(
        () => S && S.STATE.slideshow.hasInitialized && S.STATE.slideshow.totalItems > 0,
        10000,
        "inicializacao",
      );
      await waitFor(
        () => document.querySelector(".slide.active"),
        6000,
        "primeiro slide",
      );
    }
    await scenarios[scenario]();
  } catch (error) {
    write(false, { error: String(error), stack: error && error.stack });
  }
})();
</script>
</body></html>`;

async function runScenario(name) {
  const server = http.createServer(async (req, res) => {
    const url = new URL(req.url, "http://localhost");
    if (url.pathname === "/" || url.pathname === "/test.html") {
      res.writeHead(200, { "content-type": "text/html; charset=utf-8" });
      res.end(html(name));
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
    if (url.pathname.includes("/Images/")) {
      res.writeHead(200, {
        "content-type": "image/png",
        "cache-control": "max-age=60",
      });
      res.end(PNG);
      return;
    }
    res.writeHead(404);
    res.end();
  });

  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  const port = server.address().port;
  const url = `http://127.0.0.1:${port}/?scenario=${encodeURIComponent(name)}`;
  let dom = "";
  try {
    const { stdout, stderr } = await run(
      CHROME,
      [
        "--headless=new",
        "--no-sandbox",
        "--disable-gpu",
        "--disable-dev-shm-usage",
        "--virtual-time-budget=30000",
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
    assert.equal(
      result.ok,
      true,
      JSON.stringify(result.detail, null, 2),
    );
  });
}
