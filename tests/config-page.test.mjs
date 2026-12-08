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
  TrendingEnabled: true,
  TrendingUrl: "http://seerr:5055",
  TrendingWindow: "week",
  TrendingPages: 4,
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
    LayoutDesktop: "plate",
    LayoutMobile: "classic",
    AllowUserLayout: false,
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
      document.querySelector(".mediaBarTitle").textContent,
      "Media Bar Plus settings",
      "titulo da pagina",
    );
    assert.equal(
      document.querySelector(".mediaBarBrandName").textContent,
      "Media Bar Plus",
      "marca da pagina",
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
    assert.equal(
      document.querySelector("[data-id=selLayoutDesktop]").value,
      "plate",
      "LayoutDesktop",
    );
    assert.equal(
      document.querySelector("[data-id=selLayoutMobile]").value,
      "classic",
      "LayoutMobile",
    );
    assert.equal(
      document.querySelector("[data-id=chkAllowUserLayout]").checked,
      false,
      "AllowUserLayout",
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
      "9d98372c-f86d-4053-b058-403201e4484b",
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
    assert.equal(config.WebConfig.LayoutDesktop, "plate", "LayoutDesktop");
    assert.equal(config.WebConfig.LayoutMobile, "classic", "LayoutMobile");
    assert.equal(config.WebConfig.AllowUserLayout, false, "AllowUserLayout");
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

  "carrega os campos do trending": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "campos do trending",
    );

    assert.equal(
      document.querySelector("[data-id=chkTrendingEnabled]").checked,
      true,
      "TrendingEnabled",
    );
    assert.equal(
      document.querySelector("[data-id=txtTrendingUrl]").value,
      "http://seerr:5055",
      "TrendingUrl",
    );
    assert.equal(
      document.querySelector("[data-id=txtTrendingApiKey]").value,
      "",
      "campo da chave deveria nascer vazio",
    );
    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Saved. Leave blank to keep it.",
      "estado da chave salva",
    );
    const removeButton = document.querySelector("#removeTrendingApiKey");
    assert.equal(removeButton.hidden, false, "botao remover escondido");
    assert.equal(
      getComputedStyle(removeButton).display === "none",
      false,
      "botao remover com display none",
    );
    assert.equal(
      document.querySelector("[data-id=selTrendingWindow]").value,
      "week",
      "TrendingWindow",
    );
    assert.equal(
      document.querySelector("[data-id=numTrendingPages]").value,
      "4",
      "TrendingPages",
    );
    write(true, {});
  },

  "salva os campos do trending": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    document.querySelector("[data-id=chkTrendingEnabled]").checked = false;
    document.querySelector("[data-id=txtTrendingUrl]").value =
      "http://outro:5055";
    document.querySelector("[data-id=txtTrendingApiKey]").value = "nova-chave";
    document.querySelector("[data-id=selTrendingWindow]").value = "day";
    document.querySelector("[data-id=numTrendingPages]").value = "2";

    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(
      () => window.__saved.length === 1 && window.__secretPosts.length === 1,
      4000,
      "envio",
    );

    const { config } = window.__saved[0];
    assert.equal(config.TrendingEnabled, false, "TrendingEnabled");
    assert.equal(config.TrendingUrl, "http://outro:5055", "TrendingUrl");
    assert.equal(
      Object.hasOwn(config, "TrendingApiKey"),
      false,
      "chave foi para o xml",
    );
    assert.equal(config.TrendingWindow, "day", "TrendingWindow");
    assert.equal(config.TrendingPages, 2, "TrendingPages");
    assert.equal(window.__secretPosts.length, 1, "rota do segredo");
    assert.equal(window.__secretPosts[0].type, "POST", "metodo do segredo");
    assert.equal(
      JSON.parse(window.__secretPosts[0].data).seerrApiKey,
      "nova-chave",
      "chave enviada para a rota",
    );
    assert.equal(
      JSON.parse(window.__secretPosts[0].data).clearSeerrApiKey,
      false,
      "clear enviado no save",
    );
    assert.equal(
      JSON.stringify(
        window.__callOrder.filter((item) => item !== "secrets-load"),
      ),
      JSON.stringify(["secrets", "config"]),
      "ordem do save",
    );
    assert.equal(
      document.querySelector("[data-id=txtTrendingApiKey]").value,
      "",
      "campo da chave nao foi limpo",
    );
    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Saved. Leave blank to keep it.",
      "estado depois do save",
    );
    assert.equal(
      document.querySelector("#removeTrendingApiKey").hidden,
      false,
      "botao remover escondido depois do save",
    );
    write(true, {});
  },

  "chave do seerr fica mascarada": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    const key = document.querySelector("[data-id=txtTrendingApiKey]");
    assert.equal(key.type, "password", "campo da chave nao e password");
    assert.equal(key.value, "", "campo da chave nao nasceu vazio");
    assert.equal(
      JSON.stringify(window.MediaBarConfig).includes("chave-servidor"),
      false,
      "chave apareceu no config da home",
    );
    assert.equal(
      JSON.stringify(window.__serverConfig).includes("chave-servidor"),
      false,
      "chave apareceu no xml lido pela pagina",
    );
    write(true, {});
  },

  "teste salva antes de chamar o endpoint": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    document.querySelector("[data-id=txtTrendingUrl]").value =
      "http://teste:5055";
    document.querySelector("#testTrending").click();
    await waitFor(() => window.__ajaxCalls.length === 1, 4000, "ajax");

    assert.equal(window.__saved.length, 1, "nao salvou antes de testar");
    assert.equal(
      window.__saved[0].config.TrendingUrl,
      "http://teste:5055",
      "testou um formulario pela metade",
    );
    assert.equal(window.__ajaxCalls[0].type, "POST", "metodo do teste");
    assert.equal(
      window.__ajaxCalls[0].url.includes("MediaBarPlus/Trending/Refresh"),
      true,
      "url do teste",
    );
    assert.equal(
      window.__ajaxCalls[0].dataType,
      "json",
      "resposta do teste sem dataType",
    );
    assert.equal(
      window.__secretPosts.length,
      0,
      "teste sem chave digitada chamou a rota do segredo",
    );
    assert.equal(window.__processed, 0, "teste recarregou o dashboard");
    write(true, {});
  },

  "teste com chave digitada salva a chave antes do refresh": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    document.querySelector("[data-id=txtTrendingApiKey]").value =
      "chave-do-teste";
    document.querySelector("#testTrending").click();
    await waitFor(() => window.__refreshCalls.length === 1, 4000, "refresh");

    assert.equal(
      JSON.stringify(
        window.__callOrder.filter((item) => item !== "secrets-load"),
      ),
      JSON.stringify(["secrets", "config", "refresh"]),
      "ordem do teste com chave",
    );
    assert.equal(window.__secretPosts.length, 1, "chave nao foi salva");
    assert.equal(window.__saved.length, 1, "config nao foi salva");
    assert.equal(
      document
        .querySelector("#trendingTestStatus")
        .textContent.includes("chave-do-teste"),
      false,
      "status vazou a chave",
    );
    write(true, {});
  },

  "teste com sucesso mostra os contadores": async () => {
    await waitFor(
      () => !document.querySelector("#testTrending").disabled,
      4000,
      "teste habilitado",
    );

    window.__ajaxResult = {
      configured: true,
      reachable: true,
      candidates: 20,
      matched: 5,
    };
    document.querySelector("#testTrending").click();
    await waitFor(
      () =>
        document
          .querySelector("#trendingTestStatus")
          .textContent.includes("20 trending"),
      4000,
      "status do teste",
    );
    assert.equal(
      document
        .querySelector("#trendingTestStatus")
        .textContent.includes("5 in your library"),
      true,
      "contador da biblioteca",
    );
    write(true, {});
  },

  "aba trending traz a opcao de logos": async () => {
    await waitFor(
      () => document.querySelector("[data-id=chkFetchMissingLogos]") !== null,
      4000,
      "checkbox de logos",
    );

    const checkbox = document.querySelector("[data-id=chkFetchMissingLogos]");
    assert.equal(checkbox.checked, true, "logos ligados por padrao");
    assert.equal(
      checkbox.getAttribute("aria-label"),
      "Fetch missing logos",
      "rotulo do checkbox",
    );
    assert.equal(
      checkbox
        .closest(".mediaBarSwitchRow")
        .querySelector(".mediaBarHint")
        .textContent.trim(),
      "Only downloads images that are missing. Existing images are never replaced.",
      "hint do checkbox",
    );
    write(true, {});
  },

  "salvar guarda a opcao de logos": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    document.querySelector("[data-id=chkFetchMissingLogos]").checked = false;
    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(() => window.__saved.length === 1, 4000, "envio");

    assert.equal(
      window.__saved[0].config.FetchMissingLogos,
      false,
      "opcao de logos nao foi salva",
    );
    write(true, {});
  },

  "teste com sucesso mostra com logo": async () => {
    await waitFor(
      () => !document.querySelector("#testTrending").disabled,
      4000,
      "teste habilitado",
    );

    window.__ajaxResult = {
      configured: true,
      reachable: true,
      candidates: 20,
      matched: 5,
      withLogo: 3,
    };
    document.querySelector("#testTrending").click();
    await waitFor(
      () =>
        document.querySelector("#trendingTestStatus").textContent ===
        "20 trending, 5 in your library, 3 with logo.",
      4000,
      "status com logo",
    );
    write(true, {});
  },

  "teste com trending desligado avisa que esta desligado": async () => {
    await waitFor(
      () => !document.querySelector("#testTrending").disabled,
      4000,
      "teste habilitado",
    );

    document.querySelector("[data-id=chkTrendingEnabled]").checked = false;
    window.__ajaxResult = {
      configured: true,
      reachable: true,
      candidates: 20,
      matched: 5,
    };
    document.querySelector("#testTrending").click();
    await waitFor(
      () =>
        document.querySelector("#trendingTestStatus").textContent ===
        "Connection OK. Trending is off.",
      4000,
      "aviso de trending desligado",
    );
    assert.equal(
      window.__saved[0].config.TrendingEnabled,
      false,
      "config salva com o trending desligado",
    );
    assert.equal(
      document.querySelector("#trendingTestStatus").dataset.state,
      "ok",
      "estado do aviso",
    );
    write(true, {});
  },

  "teste com erro do seerr mostra o erro": async () => {
    await waitFor(
      () => !document.querySelector("#testTrending").disabled,
      4000,
      "teste habilitado",
    );

    window.__ajaxResult = {
      configured: true,
      reachable: false,
      error: "HTTP 401",
    };
    document.querySelector("#testTrending").click();
    await waitFor(
      () =>
        document
          .querySelector("#trendingTestStatus")
          .textContent.includes("HTTP 401"),
      4000,
      "erro do teste",
    );
    assert.equal(
      document
        .querySelector("#trendingTestStatus")
        .textContent.includes("chave-servidor"),
      false,
      "o status vazou a chave",
    );
    write(true, {});
  },

  "teste sem conexao mostra indisponivel": async () => {
    await waitFor(
      () => !document.querySelector("#testTrending").disabled,
      4000,
      "teste habilitado",
    );

    window.__ajaxResult = {
      configured: true,
      reachable: false,
      error: "unreachable",
    };
    document.querySelector("#testTrending").click();
    await waitFor(
      () =>
        document.querySelector("#trendingTestStatus").textContent ===
        "Seerr is unreachable.",
      4000,
      "status sem conexao",
    );

    await waitFor(
      () => !document.querySelector("#testTrending").disabled,
      4000,
      "teste habilitado de novo",
    );
    window.__ajaxResult = {
      configured: true,
      reachable: false,
      error: "timeout",
    };
    document.querySelector("#testTrending").click();
    await waitFor(
      () =>
        document.querySelector("#trendingTestStatus").textContent ===
        "Seerr timed out.",
      4000,
      "status de tempo esgotado",
    );
    write(true, {});
  },

  "teste com excecao mostra falha generica": async () => {
    await waitFor(
      () => !document.querySelector("#testTrending").disabled,
      4000,
      "teste habilitado",
    );

    window.__ajaxFailure = true;
    document.querySelector("#testTrending").click();
    await waitFor(
      () =>
        document.querySelector("#trendingTestStatus").textContent ===
        "Connection failed.",
      4000,
      "falha generica",
    );
    write(true, {});
  },

  "teste falha no save nao chama o endpoint": async () => {
    await waitFor(
      () => !document.querySelector("#testTrending").disabled,
      4000,
      "teste habilitado",
    );

    window.__saveFailure = true;
    document.querySelector("#testTrending").click();
    await waitFor(
      () =>
        document
          .querySelector("#trendingTestStatus")
          .textContent.includes("Could not save the settings"),
      4000,
      "falha do save",
    );
    assert.equal(window.__ajaxCalls.length, 0, "chamou o endpoint sem salvar");
    write(true, {});
  },

  "carrega sem chave no servidor": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    assert.equal(
      document.querySelector("[data-id=txtTrendingApiKey]").value,
      "",
      "campo da chave deveria nascer vazio",
    );
    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Not set.",
      "estado sem chave",
    );
    const removeButton = document.querySelector("#removeTrendingApiKey");
    assert.equal(removeButton.hidden, true, "botao remover visivel sem chave");
    assert.equal(
      getComputedStyle(removeButton).display,
      "none",
      "botao remover com display diferente de none",
    );
    write(true, {});
  },

  "falha ao consultar o estado da chave": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Could not check key state.",
      "estado de falha do segredo",
    );
    assert.equal(
      document.querySelector("#removeTrendingApiKey").hidden,
      true,
      "botao remover visivel com falha do segredo",
    );
    assert.equal(
      document.querySelector("#saveConfig").disabled,
      false,
      "pagina ficou inutilizavel com a falha do segredo",
    );
    write(true, {});
  },

  "ignora chave vinda no xml": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    assert.equal(
      document.querySelector("[data-id=txtTrendingApiKey]").value,
      "",
      "campo aceitou a chave do xml",
    );
    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Saved. Leave blank to keep it.",
      "estado da chave",
    );

    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(() => window.__saved.length === 1, 4000, "envio");
    assert.equal(
      Object.hasOwn(window.__saved[0].config, "TrendingApiKey"),
      false,
      "chave voltou para o xml",
    );
    write(true, {});
  },

  "limpa campo preenchido pelo navegador": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    assert.equal(
      document.querySelector("[data-id=txtTrendingApiKey]").value,
      "",
      "campo preenchido pelo navegador nao foi limpo",
    );
    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Saved. Leave blank to keep it.",
      "estado da chave",
    );
    write(true, {});
  },

  "salvar sem digitar chave nao chama a rota do segredo": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(() => window.__saved.length === 1, 4000, "envio");

    const { config } = window.__saved[0];
    assert.equal(
      Object.hasOwn(config, "TrendingApiKey"),
      false,
      "chave foi para o xml",
    );
    assert.equal(
      window.__secretPosts.length,
      0,
      "salvar sem chave chamou a rota do segredo",
    );
    assert.equal(
      document.querySelector("[data-id=txtTrendingApiKey]").value,
      "",
      "campo da chave mudou sozinho",
    );
    write(true, {});
  },

  "remover a chave": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    const removeButton = document.querySelector("#removeTrendingApiKey");
    assert.equal(removeButton.hidden, false, "botao remover escondido");
    removeButton.click();
    await waitFor(
      () =>
        document.querySelector("[data-id=trendingApiKeyState]").textContent ===
        "Not set.",
      4000,
      "remocao",
    );

    assert.equal(window.__secretPosts[0].type, "POST", "metodo da remocao");
    assert.equal(
      JSON.parse(window.__secretPosts[0].data).clearSeerrApiKey,
      true,
      "clear nao foi enviado",
    );
    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Not set.",
      "estado depois da remocao",
    );
    assert.equal(
      document.querySelector("[data-id=txtTrendingApiKey]").value,
      "",
      "campo da chave depois da remocao",
    );
    assert.equal(removeButton.hidden, true, "botao remover continua visivel");
    assert.equal(
      getComputedStyle(removeButton).display,
      "none",
      "botao remover com display diferente de none",
    );
    assert.equal(window.__saved.length, 0, "remover a chave salvou a config");
    write(true, {});
  },

  "falha ao remover a chave": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    window.__secretsClearFailure = true;
    const removeButton = document.querySelector("#removeTrendingApiKey");
    removeButton.click();
    await waitFor(
      () =>
        document.querySelector("#trendingTestStatus").textContent ===
        "Could not remove the key.",
      4000,
      "falha da remocao",
    );

    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Saved. Leave blank to keep it.",
      "estado mudou depois da falha",
    );
    assert.equal(removeButton.disabled, false, "botao nao foi reabilitado");
    assert.equal(window.__secretPosts.length, 1, "tentativas da remocao");
    write(true, {});
  },

  "falha ao salvar a chave": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    window.__secretsSaveFailure = true;
    document.querySelector("[data-id=txtTrendingApiKey]").value = "chave-nova";
    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(
      () =>
        document.querySelector("#trendingTestStatus").textContent ===
        "Could not save the API key.",
      4000,
      "falha do segredo",
    );

    assert.equal(window.__saved.length, 0, "salvou a config com o segredo falhando");
    assert.equal(window.__processed, 0, "processou sucesso com o segredo falhando");
    assert.equal(
      document.querySelector("[data-id=txtTrendingApiKey]").value,
      "chave-nova",
      "campo perdeu o texto digitado",
    );
    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Saved. Leave blank to keep it.",
      "estado virou Not set depois da falha",
    );
    write(true, {});
  },

  "chave salva e config falha": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    window.__saveFailure = true;
    document.querySelector("[data-id=txtTrendingApiKey]").value = "chave-nova";
    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(
      () =>
        document.querySelector("#trendingTestStatus").textContent ===
        "Key saved; settings not saved.",
      4000,
      "falha da config depois da chave",
    );

    assert.equal(window.__secretPosts.length, 1, "chave nao foi salva");
    assert.equal(window.__processed, 0, "processou sucesso com a config falhando");
    assert.equal(
      document.querySelector("[data-id=txtTrendingApiKey]").value,
      "chave-nova",
      "campo perdeu o texto digitado",
    );
    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Saved. Leave blank to keep it.",
      "estado depois da chave salva",
    );
    write(true, {});
  },

  "contrato errado ao salvar a chave": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    window.__secretsSaveResult = false;
    document.querySelector("[data-id=txtTrendingApiKey]").value = "chave-nova";
    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(
      () =>
        document.querySelector("#trendingTestStatus").textContent ===
        "Could not save the API key.",
      4000,
      "contrato errado do segredo",
    );

    assert.equal(window.__saved.length, 0, "salvou a config mesmo com contrato errado");
    assert.equal(
      document.querySelector("[data-id=txtTrendingApiKey]").value,
      "chave-nova",
      "campo perdeu o texto digitado",
    );
    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Saved. Leave blank to keep it.",
      "estado virou Not set com o contrato errado",
    );
    write(true, {});
  },

  "contrato errado ao remover a chave": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    window.__secretsClearResult = true;
    document.querySelector("#removeTrendingApiKey").click();
    await waitFor(
      () =>
        document.querySelector("#trendingTestStatus").textContent ===
        "Could not remove the key.",
      4000,
      "contrato errado da remocao",
    );

    assert.equal(
      document.querySelector("[data-id=trendingApiKeyState]").textContent,
      "Saved. Leave blank to keep it.",
      "estado virou Not set com o contrato errado",
    );
    assert.equal(
      document.querySelector("#removeTrendingApiKey").hidden,
      false,
      "botao remover sumiu com a falha",
    );
    write(true, {});
  },

  "teste fica desabilitado durante e volta": async () => {
    await waitFor(
      () => !document.querySelector("#testTrending").disabled,
      4000,
      "teste habilitado",
    );

    window.__ajaxDelay = 600;
    document.querySelector("#testTrending").click();
    await waitFor(() => window.__ajaxCalls.length === 1, 4000, "ajax");
    assert.equal(
      document.querySelector("#testTrending").disabled,
      true,
      "teste habilitado durante o teste",
    );
    assert.equal(
      document.querySelector("#saveConfig").disabled,
      true,
      "save habilitado durante o teste",
    );
    await waitFor(
      () => !document.querySelector("#testTrending").disabled,
      4000,
      "teste reabilitado",
    );
    assert.equal(
      document.querySelector("#saveConfig").disabled,
      false,
      "save nao voltou",
    );
    write(true, {});
  },

  "teste bloqueado antes do load": async () => {
    const test = document.querySelector("#testTrending");
    assert.equal(test.disabled, true, "teste habilitado antes do load");
    await waitFor(() => !test.disabled, 4000, "teste habilitado depois do load");
    write(true, {});
  },

  "quatro abas e a nav acompanham": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=txtTrendingUrl]").value ===
        "http://seerr:5055",
      4000,
      "formulario preenchido",
    );

    const nav = Array.from(
      document.querySelectorAll(".mediaBarNavItem[data-tab]"),
    );
    assert.equal(nav.length, 4, "itens da nav");
    assert.equal(
      JSON.stringify(nav.map((item) => item.dataset.tab)),
      JSON.stringify(["general", "web-config", "layout", "trending"]),
      "abas da nav",
    );

    const panels = Array.from(document.querySelectorAll(".mediaBarPanel"));
    assert.equal(
      JSON.stringify(panels.map((panel) => panel.id)),
      JSON.stringify(["general", "web-config", "layout", "trending"]),
      "paineis",
    );

    const layout = document.querySelector(
      '.mediaBarNavItem[data-tab="layout"]',
    );
    layout.click();
    assert.equal(
      document.getElementById("layout").style.display,
      "block",
      "layout nao abriu",
    );
    assert.equal(
      document.getElementById("web-config").style.display,
      "none",
      "web config nao fechou",
    );

    const trending = document.querySelector(
      '.mediaBarNavItem[data-tab="trending"]',
    );
    trending.click();
    assert.equal(
      document.getElementById("trending").style.display,
      "block",
      "trending nao abriu",
    );
    assert.equal(
      document.getElementById("general").style.display,
      "none",
      "geral nao fechou",
    );
    assert.equal(
      document.getElementById("web-config").style.display,
      "none",
      "web config nao fechou",
    );
    assert.equal(
      document.getElementById("layout").style.display,
      "none",
      "layout nao fechou",
    );
    assert.equal(trending.classList.contains("is-active"), true, "nav ativa");

    const general = document.querySelector(
      '.mediaBarNavItem[data-tab="general"]',
    );
    general.click();
    assert.equal(
      document.getElementById("general").style.display,
      "block",
      "geral nao voltou",
    );
    assert.equal(general.classList.contains("is-active"), true, "nav geral");
    assert.equal(
      trending.classList.contains("is-active"),
      false,
      "nav antiga continuou ativa",
    );
    write(true, {});
  },

  "saveConfig fica na barra de salvar": async () => {
    const bar = document.querySelector(".mediaBarSaveBar");
    assert.ok(bar, "barra de salvar ausente");
    assert.ok(bar.querySelector("#saveConfig"), "save fora da barra");
    write(true, {});
  },

  "avisa quando o original esta instalado": async () => {
    await waitFor(
      () => document.querySelector("#originalMediaBarWarning").hidden === false,
      4000,
      "aviso visivel",
    );
    assert.equal(
      window.__loadId,
      "9d98372c-f86d-4053-b058-403201e4484b",
      "config lida pelo guid novo",
    );
    write(true, {});
  },

  "esconde o aviso sem o original": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );
    assert.equal(
      document.querySelector("#originalMediaBarWarning").hidden,
      true,
      "aviso escondido",
    );
    write(true, {});
  },

  "aba layout carrega os tres campos": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    const tab = document.querySelector('.mediaBarNavItem[data-tab="layout"]');
    assert(tab, "aba layout ausente");
    tab.click();
    assert.equal(
      document.getElementById("layout").style.display,
      "block",
      "aba layout nao abriu",
    );

    assert.equal(
      document.querySelector("[data-id=selLayoutDesktop]").value,
      "plate",
      "valor do layout de computador",
    );
    assert.equal(
      document.querySelector("[data-id=selLayoutMobile]").value,
      "classic",
      "valor do layout de celular",
    );
    assert.equal(
      document.querySelector("[data-id=chkAllowUserLayout]").checked,
      false,
      "valor da escolha do usuario",
    );
    write(true, {});
  },

  "aba layout usa padroes quando faltam campos": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=selLayoutDesktop]").value !== "",
      4000,
      "campos de layout preenchidos",
    );

    const desktop = document.querySelector("[data-id=selLayoutDesktop]");
    const mobile = document.querySelector("[data-id=selLayoutMobile]");
    const allow = document.querySelector("[data-id=chkAllowUserLayout]");
    assert.equal(desktop.value, "marquee", "padrao do computador");
    assert.equal(mobile.value, "marquee", "padrao do celular");
    assert.equal(allow.checked, true, "escolha ligada por padrao");
    assert(desktop.value !== "undefined", "undefined no computador");
    assert(mobile.value !== "undefined", "undefined no celular");
    write(true, {});
  },

  "aba layout oferece os tres nos dois selects": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    const values = (id) =>
      Array.from(
        document.querySelector(`[data-id=${id}]`).options,
        (option) => option.value,
      );
    const expected = ["plate", "marquee", "classic"];
    assert.equal(
      JSON.stringify(values("selLayoutDesktop")),
      JSON.stringify(expected),
      "opcoes do computador",
    );
    assert.equal(
      JSON.stringify(values("selLayoutMobile")),
      JSON.stringify(expected),
      "opcoes do celular",
    );
    write(true, {});
  },

  "salvar guarda os campos de layout": async () => {
    await waitFor(
      () =>
        document.querySelector("[data-id=numShuffleInterval]").value === "4321",
      4000,
      "formulario preenchido",
    );

    document.querySelector("[data-id=selLayoutDesktop]").value = "classic";
    document.querySelector("[data-id=selLayoutMobile]").value = "marquee";
    document.querySelector("[data-id=chkAllowUserLayout]").checked = true;

    const save = document.querySelector("#saveConfig");
    await waitFor(() => !save.disabled, 4000, "save habilitado");
    save.click();
    await waitFor(() => window.__saved.length === 1, 4000, "envio");

    const { config } = window.__saved[0];
    assert.equal(config.WebConfig.LayoutDesktop, "classic", "LayoutDesktop");
    assert.equal(config.WebConfig.LayoutMobile, "marquee", "LayoutMobile");
    assert.equal(config.WebConfig.AllowUserLayout, true, "AllowUserLayout");
    assert.equal(
      config.WebConfig.ShuffleInterval,
      4321,
      "o resto da configuracao sumiu",
    );
    write(true, {});
  },
};

const CONFIG_HTML = await readFile(
  path.join(REPO, "src/Jellyfin.Plugin.MediaBar/Configuration/config.html"),
  "utf8",
);

test("html nao promete mostrar a chave e esconde o botao", () => {
  assert.equal(
    CONFIG_HTML.includes("this admin page shows it masked"),
    false,
    "texto antigo da chave ainda esta no html",
  );
  assert.equal(
    CONFIG_HTML.includes("trendingApiKeyState"),
    true,
    "estado da chave ausente",
  );
  assert.equal(
    CONFIG_HTML.includes("#mediaBarPlusConfigurationPage [hidden]"),
    true,
    "regra de hidden ausente",
  );
  assert.equal(
    CONFIG_HTML.includes('id="removeTrendingApiKey"'),
    true,
    "botao remover ausente",
  );
});

test("html da aba layout tem ordem, campos e textos", () => {
  const web = CONFIG_HTML.indexOf('data-tab="web-config"');
  const layout = CONFIG_HTML.indexOf('data-tab="layout"');
  const trending = CONFIG_HTML.indexOf('data-tab="trending"');
  assert.ok(web >= 0 && layout > web && trending > layout, "ordem das abas");

  for (const id of [
    "selLayoutDesktop",
    "selLayoutMobile",
    "chkAllowUserLayout",
    'id="layout"',
    'class="mediaBarPanel"',
  ]) {
    assert.equal(CONFIG_HTML.includes(id), true, `campo ausente: ${id}`);
  }

  for (const text of [
    "Default layout on computers",
    "Default layout on phones and tablets",
    "Let each user choose their own layout",
    "What each device gets",
    "Used when a user has no saved layout, or when user choice is off. TVs use this layout.",
    "The same layouts as computers. Jellyfin decides the device mode; the browser is not guessed.",
    "When on, a saved choice wins over the default. When off, everyone uses the device default. Saved choices are kept and apply again when you turn this back on.",
    "User choices are ignored while this is off. They are kept on the device and apply again when you turn it back on.",
  ]) {
    assert.equal(CONFIG_HTML.includes(text), true, `texto ausente: ${text}`);
  }
});

const SCENARIO_FLAGS = {
  "funciona sem window.MediaBarConfig": { skipMediaBarConfig: true },
  "reabilita com a config desabilitada": { serverEnabled: "Disabled" },
  "save bloqueado antes do load": { loadDelay: 800 },
  "save continua bloqueado se o load falhar": { loadFailure: true },
  "teste bloqueado antes do load": { loadDelay: 800 },
  "avisa quando o original esta instalado": { originalInstalled: true },
  "carrega sem chave no servidor": { hasSeerrApiKey: false },
  "falha ao consultar o estado da chave": { secretsLoadFailure: true },
  "ignora chave vinda no xml": { serverSendsKey: true },
  "limpa campo preenchido pelo navegador": { prefilledKey: true },
  "aba layout usa padroes quando faltam campos": { missingLayoutFields: true },
};

const FAKES = (scenario) => {
  const flags = SCENARIO_FLAGS[scenario] || {};
  const serverEnabled = flags.serverEnabled
    ? `window.__serverConfig.Enabled = ${JSON.stringify(flags.serverEnabled)};`
    : "";
  const mediaBarConfig = flags.skipMediaBarConfig
    ? ""
    : `window.MediaBarConfig = Object.assign(structuredClone(window.__serverConfig.WebConfig), { Enabled: window.__serverConfig.Enabled });`;

  return `<script>
window.__scenario = ${JSON.stringify(scenario)};
window.__saved = [];
window.__processed = 0;
window.__serverConfig = ${JSON.stringify(SERVER_CONFIG)};
${flags.serverSendsKey ? 'window.__serverConfig.TrendingApiKey = "chave-servidor";' : ""}
${serverEnabled}
${flags.originalInstalled ? "window.__serverConfig.WebConfig.OriginalMediaBarInstalled = true;" : ""}
${flags.missingLayoutFields ? "delete window.__serverConfig.WebConfig.LayoutDesktop; delete window.__serverConfig.WebConfig.LayoutMobile; delete window.__serverConfig.WebConfig.AllowUserLayout;" : ""}
${mediaBarConfig}
window.__loadDelay = ${flags.loadDelay || 0};
window.__loadFailure = ${Boolean(flags.loadFailure)};
window.__saveFailure = false;
window.__ajaxFailure = false;
window.__ajaxDelay = 0;
window.__ajaxResult = { configured: true, reachable: true, candidates: 20, matched: 5 };
window.__ajaxCalls = [];
window.__refreshCalls = [];
window.__secretCalls = [];
window.__secretPosts = [];
window.__callOrder = [];
window.__hasSeerrApiKey = ${flags.hasSeerrApiKey === false ? "false" : "true"};
window.__secretsLoadFailure = ${Boolean(flags.secretsLoadFailure)};
window.__secretsSaveFailure = false;
window.__secretsClearFailure = false;
window.__secretsSaveResult = undefined;
window.__secretsClearResult = undefined;
window.Dashboard = {
  showLoadingMsg() {},
  hideLoadingMsg() {},
  processPluginConfigurationUpdateResult() {
    window.__processed += 1;
  },
};
window.ApiClient = {
  isLoggedIn: () => false,
  getUrl: (value) => "/" + value,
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
    window.__callOrder.push("config");
    window.__saved.push({ id, config: structuredClone(config) });
    if (window.__saveFailure) return Promise.reject(new Error("falha de teste"));
    return Promise.resolve();
  },
  ajax(options) {
    const url = options.url || "";
    const isSecrets = url.includes("MediaBarPlus/Secrets");
    const isRefresh = url.includes("MediaBarPlus/Trending/Refresh");
    if (isSecrets) {
      window.__secretCalls.push(options);
      if (options.type === "POST") {
        window.__secretPosts.push(options);
        window.__callOrder.push("secrets");
      } else {
        window.__callOrder.push("secrets-load");
      }
    } else {
      window.__ajaxCalls.push(options);
      if (isRefresh) {
        window.__refreshCalls.push(options);
        window.__callOrder.push("refresh");
      }
    }

    const respond = () => {
      if (isSecrets) {
        if (options.type === "GET") {
          if (window.__secretsLoadFailure) throw new Error("falha de segredo");
          return { hasSeerrApiKey: window.__hasSeerrApiKey === true };
        }

        const body = JSON.parse(options.data || "{}");
        if (body.clearSeerrApiKey === true) {
          if (window.__secretsClearFailure) throw new Error("falha de segredo");
          const clearResult =
            window.__secretsClearResult === undefined
              ? false
              : window.__secretsClearResult;
          window.__hasSeerrApiKey = clearResult;
          return { hasSeerrApiKey: clearResult };
        }

        if (window.__secretsSaveFailure) throw new Error("falha de segredo");
        const saveResult =
          window.__secretsSaveResult === undefined
            ? true
            : window.__secretsSaveResult;
        window.__hasSeerrApiKey = saveResult;
        return { hasSeerrApiKey: saveResult };
      }

      if (window.__ajaxFailure) throw new Error("falha de ajax");
      const data = structuredClone(window.__ajaxResult);
      if (options.dataType === "json") return data;
      return new Response(JSON.stringify(data), {
        headers: { "Content-Type": "application/json" },
      });
    };

    if (isRefresh && window.__ajaxDelay > 0) {
      return new Promise((resolve, reject) => {
        setTimeout(() => {
          try {
            resolve(respond());
          } catch (error) {
            reject(error);
          }
        }, window.__ajaxDelay);
      });
    }
    return Promise.resolve().then(respond);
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

const pageFor = (name) => {
  const flags = SCENARIO_FLAGS[name] || {};
  const prefill = flags.prefilledKey
    ? '<script>document.querySelector("[data-id=txtTrendingApiKey]").value = "chave-antiga";</script>'
    : "";
  return CONFIG_HTML.replace("<body>", `<body>\n${FAKES(name)}`).replace(
    "</body>",
    `${prefill}<script src="/slideshowpure.js"></script>\n${RUNNER}\n</body>`,
  );
};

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
