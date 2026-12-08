// Ferramenta de medição do zoom do backdrop. Não é um teste da suíte.
// Uso: node tests/zoom-probe.mjs --label antes --out /tmp/opencode/zoom/antes.json
//
// Sobe um Chrome headless com CDP, serve o CSS real do plugin e o CSS real do
// Jellyfin, monta um slide como o da home e mede:
// - will-change, transform, animação e filtro do backdrop;
// - duração e estado da animação de zoom;
// - tamanho pedido da imagem (URL) e tamanho decodificado (naturalWidth);
// - intervalos entre quadros (rAF) e Long Animation Frames (LoAF) do Chrome;
// - pausa do zoom pela classe animations-paused, quando --pause é usado.
import { execFileSync, spawn } from "node:child_process";
import http from "node:http";
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";

const REPO = path.resolve(import.meta.dirname, "..");
const CHROME = process.env.CHROME || "google-chrome";
const JELLYFIN_CSS =
  process.env.JELLYFIN_CSS ||
  "/home/tavares/Documentos/jellyfin-dev/web-client-source/dist/main.jellyfin.62ea10d695d4592fccae.css";
const IMAGE = process.env.ZOOM_IMAGE || "/tmp/opencode/zoom/backdrop.jpg";

function arg(name, fallback = null) {
  const index = process.argv.indexOf(`--${name}`);
  return index !== -1 && process.argv[index + 1] ? process.argv[index + 1] : fallback;
}

const label = arg("label", "medicao");
const out = arg("out", null);
const duration = Number(arg("duration", "12000"));
const maxWidth = Number(arg("max-width", "0"));
const pause = process.argv.includes("--pause");
const reduce = process.argv.includes("--reduce");
const animate = !process.argv.includes("--no-animate");
const clip = arg("clip", "");
const port = Number(arg("viewport-width", "1280"));
const height = Number(arg("viewport-height", "800"));

const imageUrl = maxWidth > 0 ? `/backdrop.jpg?maxWidth=${maxWidth}&quality=60` : "/backdrop.jpg";

const page = `<!doctype html>
<html lang="pt-BR"><head><meta charset="utf-8"><title>zoom</title>
<link rel="stylesheet" href="/jellyfin.css">
<link rel="stylesheet" href="/slideshowpure.css">
<style>
  html, body { margin: 0; padding: 0; background: #000; }
  :root { --ken-burns-duration: ${duration}ms; }
  .backgroundContainer { background-image: none; }
</style>
</head><body>
<div class="backgroundContainer">
  <div class="slideshow-page-backdrop" style="background-image:url('${imageUrl}')"></div>
</div>
<div class="backdropContainer"><div class="backdropImage" style="background-image:url('${imageUrl}')${clip ? `;clip-path:${clip}` : ""}"></div></div>
<div id="slides-container">
  <div class="slideshow-page-backdrop-fill ${animate ? "animate" : ""}" style="background-image:url('${imageUrl}'); background-position:center 20%; animation-duration:${duration}ms"></div>
  <div class="slide active">
    <div class="backdrop-container">
      <div class="backdrop-media ${animate ? "animate" : ""}">
        <img class="backdrop high-quality ${animate ? "animate" : ""}" src="${imageUrl}" style="animation-duration:${duration}ms" alt="">
      </div>
      <div class="backdrop-overlay"></div>
      <div class="gradient-overlay"></div>
    </div>
  </div>
</div>
<pre id="result"></pre>
<script>
(async () => {
  const label = ${JSON.stringify(label)};
  const duration = ${duration};
  const maxWidth = ${maxWidth};
  const pause = ${pause ? "true" : "false"};
  const reduce = ${reduce ? "true" : "false"};
  const animate = ${animate ? "true" : "false"};
  const clip = ${JSON.stringify(clip)};
  const img = document.querySelector("img.backdrop");
  const media = document.querySelector(".backdrop-media");
  const fill = document.querySelector(".slideshow-page-backdrop-fill");
  const layer = document.querySelector(".backgroundContainer .slideshow-page-backdrop");
  const container = document.querySelector(".backdrop-container");
  const stage = document.getElementById("slides-container");

  if (animate) {
    media.addEventListener(
      "animationend",
      (event) => {
        if (event.animationName === "frostedGlass") {
          media.classList.remove("animate");
        }
      },
      { once: true },
    );
  }

  await new Promise((resolve) => {
    if (img.complete) resolve();
    else img.addEventListener("load", resolve, { once: true });
  });
  if (img.decode) await img.decode().catch(() => {});

  const snapshot = (t) => {
    const imgStyle = getComputedStyle(img);
    const mediaStyle = getComputedStyle(media);
    const fillStyle = getComputedStyle(fill);
    const layerStyle = getComputedStyle(layer);
    const rect = img.getBoundingClientRect();
    const mediaRect = media.getBoundingClientRect();
    return {
      t: Math.round(t),
      transform: imgStyle.transform,
      imgWillChange: imgStyle.willChange,
      imgAnimation: imgStyle.animationName + " / " + imgStyle.animationDuration,
      imgFilter: imgStyle.filter,
      imgPlayState: imgStyle.animationPlayState,
      mediaWillChange: mediaStyle.willChange,
      mediaFilter: mediaStyle.filter,
      mediaAnimation:
        mediaStyle.animationName + " / " + mediaStyle.animationDuration,
      mediaPlayState: mediaStyle.animationPlayState,
      fillAnimation:
        fillStyle.animationName + " / " + fillStyle.animationDuration,
      fillPlayState: fillStyle.animationPlayState,
      fillWillChange: fillStyle.willChange,
      fillTransform: fillStyle.transform,
      fillPosition: fillStyle.backgroundPosition,
      layerOpacity: layerStyle.opacity,
      layerPosition: layerStyle.backgroundPosition,
      layerWillChange: layerStyle.willChange,
      src: img.currentSrc,
      requestedMaxWidth: new URL(img.currentSrc).searchParams.get("maxWidth"),
      naturalWidth: img.naturalWidth,
      naturalHeight: img.naturalHeight,
      rectWidth: Math.round(rect.width),
      rectHeight: Math.round(rect.height),
      mediaRectWidth: Math.round(mediaRect.width),
      mediaRectHeight: Math.round(mediaRect.height),
      dpr: window.devicePixelRatio,
    };
  };

  const t0 = performance.now();
  const samples = [];
  const gaps = [];
  const loaf = [];
  let frames = 0;
  let last = t0;
  let pausedAt = null;
  let resumedAt = null;
  let observer = null;

  try {
    observer = new PerformanceObserver((list) => {
      for (const entry of list.getEntries()) {
        loaf.push({
          duration: Math.round(entry.duration),
          renderStart: Math.round(entry.renderStart || 0),
          styleAndLayout: Math.round(entry.styleAndLayoutStart || 0),
          blocking: Math.round(entry.blockingDuration || 0),
        });
      }
    });
    observer.observe({ type: "long-animation-frame", buffered: true });
  } catch {
    observer = null;
  }

  await new Promise((resolve) => {
    const tick = (now) => {
      frames++;
      const gap = now - last;
      last = now;
      if (gap > 0) gaps.push(gap);

      const t = now - t0;
      if (samples.length === 0) samples.push(snapshot(t));
      if (t >= 1000 && !samples.some((sample) => sample.t >= 1000)) {
        samples.push(snapshot(t));
      }
      if (pause && t >= 2000 && pausedAt === null) {
        stage.classList.add("animations-paused");
        pausedAt = t;
        samples.push(snapshot(t));
      }
      if (pause && t >= 3000 && !samples.some((sample) => sample.t >= 3000)) {
        samples.push(snapshot(t));
      }
      if (pause && t >= 4000 && resumedAt === null) {
        stage.classList.remove("animations-paused");
        resumedAt = t;
        samples.push(snapshot(t));
      }
      if (t >= 5450) {
        samples.push(snapshot(t));
        resolve();
        return;
      }
      requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
    setTimeout(resolve, 7000);
  });

  observer?.disconnect();

  const sorted = gaps.slice().sort((a, b) => a - b);
  const pct = (q) =>
    sorted.length
      ? Number(sorted[Math.min(sorted.length - 1, Math.floor(q * sorted.length))].toFixed(1))
      : null;
  const result = {
    label,
    duration,
    maxWidth,
    pause,
    reduce,
    animate,
    clip,
    samples,
    frames,
    elapsed: Math.round(performance.now() - t0),
    gaps: {
      count: gaps.length,
      over20: gaps.filter((gap) => gap > 20).length,
      over33: gaps.filter((gap) => gap > 33).length,
      over50: gaps.filter((gap) => gap > 50).length,
      p50: pct(0.5),
      p95: pct(0.95),
      p99: pct(0.99),
      max: sorted.length ? Number(sorted[sorted.length - 1].toFixed(1)) : null,
    },
    loafCount: loaf.length,
    loafTotal: Math.round(loaf.reduce((sum, entry) => sum + entry.duration, 0)),
    loaf: loaf.slice(0, 20),
  };

  document.getElementById("result").textContent = JSON.stringify(result);
  return result;
})()
</script>
</body></html>`;

const imageCache = new Map();

function imageFor(width) {
  const key = width > 0 ? Math.round(width) : 0;
  if (imageCache.has(key)) return imageCache.get(key);

  let buffer;
  if (key > 0) {
    const resized = path.join(tmpdir(), `mediabar-zoom-${key}.jpg`);
    execFileSync("ffmpeg", [
      "-y",
      "-loglevel",
      "error",
      "-i",
      IMAGE,
      "-vf",
      `scale=${key}:-2`,
      "-q:v",
      "3",
      resized,
    ]);
    buffer = readFileSync(resized);
    rmSync(resized, { force: true });
  } else {
    buffer = readFileSync(IMAGE);
  }

  imageCache.set(key, buffer);
  return buffer;
}

async function serve() {
  const server = http.createServer((req, res) => {
    const url = new URL(req.url, "http://localhost");
    if (url.pathname === "/") {
      res.writeHead(200, { "content-type": "text/html; charset=utf-8" });
      res.end(page);
      return;
    }
    if (url.pathname === "/slideshowpure.css") {
      res.writeHead(200, { "content-type": "text/css" });
      res.end(readFileSync(path.join(REPO, "slideshowpure.css")));
      return;
    }
    if (url.pathname === "/jellyfin.css") {
      res.writeHead(200, { "content-type": "text/css" });
      res.end(readFileSync(JELLYFIN_CSS));
      return;
    }
    if (url.pathname === "/backdrop.jpg") {
      res.writeHead(200, { "content-type": "image/jpeg" });
      res.end(imageFor(Number(url.searchParams.get("maxWidth")) || 0));
      return;
    }
    res.writeHead(404);
    res.end();
  });
  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  return server;
}

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

async function waitForFile(file, timeoutMs) {
  const started = Date.now();
  while (Date.now() - started < timeoutMs) {
    try {
      return readFileSync(file, "utf8");
    } catch {
      await sleep(50);
    }
  }
  throw new Error("DevToolsActivePort não apareceu");
}

async function main() {
  const server = await serve();
  const serverPort = server.address().port;
  const profile = mkdtempSync(path.join(tmpdir(), "mediabar-zoom-"));
  const args = [
    "--headless=new",
    "--no-sandbox",
    "--disable-dev-shm-usage",
    `--user-data-dir=${profile}`,
    "--remote-debugging-port=0",
    `--window-size=${port},${height}`,
    "--force-device-scale-factor=1",
    ...(reduce ? ["--force-prefers-reduced-motion"] : []),
    "about:blank",
  ];
  const chrome = spawn(CHROME, args, { stdio: ["ignore", "ignore", "pipe"] });
  let stderr = "";
  chrome.stderr.on("data", (chunk) => {
    stderr += chunk.toString();
  });

  try {
    const active = await waitForFile(path.join(profile, "DevToolsActivePort"), 8000);
    const [devtoolsPort] = active.split("\n");
    const targets = await (await fetch(`http://127.0.0.1:${devtoolsPort}/json/list`)).json();
    const target = targets.find((item) => item.type === "page");
    if (!target) throw new Error("nenhuma aba do Chrome");

    const ws = new WebSocket(target.webSocketDebuggerUrl);
    await new Promise((resolve, reject) => {
      ws.onopen = resolve;
      ws.onerror = () => reject(new Error("falha no WebSocket do CDP"));
    });

    let nextId = 0;
    const pending = new Map();
    const pageErrors = [];
    ws.onmessage = (event) => {
      const message = JSON.parse(event.data);
      if (message.method === "Runtime.exceptionThrown") {
        pageErrors.push(message.params?.exceptionDetails?.exception?.description || "exceção");
      }
      if (message.id && pending.has(message.id)) {
        const { resolve, reject } = pending.get(message.id);
        pending.delete(message.id);
        if (message.error) reject(new Error(JSON.stringify(message.error)));
        else resolve(message.result);
      }
    };
    const send = (method, params = {}) =>
      new Promise((resolve, reject) => {
        const id = ++nextId;
        pending.set(id, { resolve, reject });
        ws.send(JSON.stringify({ id, method, params }));
      });

    await send("Page.enable");
    await send("Runtime.enable");
    await send("Page.navigate", { url: `http://127.0.0.1:${serverPort}/` });
    await sleep(600);

    const raw = await send("Runtime.evaluate", {
      expression:
        "(async () => { const el = document.getElementById('result'); for (let i = 0; i < 200; i++) { if (el.textContent) return JSON.parse(el.textContent); await new Promise(r => setTimeout(r, 50)); } throw new Error('sem resultado'); })()",
      awaitPromise: true,
      returnByValue: true,
    });
    if (raw.exceptionDetails) {
      throw new Error(
        JSON.stringify(raw.exceptionDetails) +
          (pageErrors.length ? " | erros da página: " + pageErrors.join(" | ") : ""),
      );
    }
    const result = raw.result.value;
    if (out) writeFileSync(out, JSON.stringify(result, null, 2) + "\n");
    console.log(JSON.stringify(result, null, 2));
    ws.close();
  } finally {
    chrome.kill("SIGTERM");
    server.close();
    await sleep(200);
    rmSync(profile, { recursive: true, force: true });
    if (stderr && stderr.includes("ERROR")) {
      process.stderr.write(stderr.split("\n").filter((line) => line.includes("ERROR")).join("\n") + "\n");
    }
  }
}

main().catch((error) => {
  console.error(error.stack || String(error));
  process.exitCode = 1;
});
