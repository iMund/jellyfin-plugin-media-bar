<h1 align="center">Media Bar Plus</h1>
<h2 align="center">A Jellyfin Plugin</h2>
<p align="center">
	<img alt="Logo" src="src/logo.png" />
	<br />
	<br />
	<a href="LICENSE.md">
		<img alt="DBAD" src="https://img.shields.io/badge/license-DBAD-blue" />
	</a>
	<a href="https://github.com/iMund/jellyfin-plugin-media-bar/releases">
		<img alt="Current Release" src="https://img.shields.io/github/release/iMund/jellyfin-plugin-media-bar.svg" />
	</a>
</p>

Based on the original Media Bar by [MakD](https://github.com/MakD/Jellyfin-Media-Bar) and [IAmParadox27](https://github.com/IAmParadox27/jellyfin-plugin-media-bar).

## Before you install

- **Uninstall the original Media Bar.** Media Bar Plus and the original both change the Jellyfin home screen and cannot run together. Settings from the original Media Bar or from the old fork are not migrated; settings from Media Bar Plus 3.1.x are kept, including the Seerr API key. Note the Seerr URL and API key before switching from those older builds.
- **Install File Transformation.** Media Bar Plus needs [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) `3.0.3.0` or newer, installed and enabled. Without it, the bar does not appear.

## Reporting Issues

Report issues with Media Bar Plus on [this repository](https://github.com/iMund/jellyfin-plugin-media-bar/issues).

## Installation

### Prerequisites
- Jellyfin `12.0` or newer. This package targets `12.0.0.0`.
- [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation) `3.0.3.0` or newer, installed and enabled. Media Bar Plus is injected into the Jellyfin web page through it. Without File Transformation the bar does not appear.

### Installing from the catalog
1. Uninstall the original Media Bar from Dashboard > Plugins and restart Jellyfin.
2. Install File Transformation and restart Jellyfin.
3. Open Dashboard > Plugins > Repositories and add:
   `https://raw.githubusercontent.com/iMund/jellyfin-plugin-media-bar/main/manifest.json`
4. Open the catalog, select Media Bar Plus and install it.
5. Restart Jellyfin and refresh the web page with the cache disabled.

The catalog installs the plugin into a folder owned by the Jellyfin user and checks the checksum of the zip.

### Installing from the zip
If you prefer to install by hand:
1. Download `MediaBarPlus-12.0.0.zip` from the releases page, or build it with `./empacotar.sh`.
2. Stop Jellyfin.
3. Uninstall the original Media Bar from Dashboard > Plugins, or move its folder out of the plugins folder. Also move any old fork folder (`Media Bar_*` or `MediaBar_*`): those builds use another plugin ID, but they change the same home screen.
4. Create a folder named `Media Bar Plus_3.4.0.0` and extract the zip into it. The zip has the DLL, `meta.json` and the logo at the root.
5. Start Jellyfin and refresh the web page with the cache disabled.

Settings from the original Media Bar or from the old fork are not migrated; settings from Media Bar Plus 3.1.x are kept. When updating from 3.1.x, the Seerr API key is moved out of the plugin XML into a server-side file automatically; you do not need to paste it again. Configure the bar again only if you came from those older builds and paste the Seerr API key. The old configuration file is left untouched.

**Seerr API key storage.** The key is stored at `data/MediaBarPlus/seerr-api-key` with mode `0600` on Linux. The settings page never shows the value: it only reports whether a key is saved and offers a "Remove key" button. The Jellyfin backup does not include `Data/MediaBarPlus`, so restoring a backup requires pasting the key again. Downgrading to 3.1.x also requires pasting the key again, because 3.1.x does not read the new file.

**File ownership.** When installing by hand, the plugin folder must have the same owner as the `plugins` folder. Jellyfin writes `meta.json` inside plugin folders at startup; if it cannot, the server does not finish starting and answers 503. On Linux, with the server stopped:

```
sudo chown -R --reference=plugins "plugins/Media Bar Plus_<version>"
```

In Docker, the owner is the PUID/PGID set in the compose file, usually `1000:1000`. `docker exec <container> id` shows root on images that switch users at startup, so it does not tell you the right user.

Media Bar Plus needs the File Transformation plugin installed and working. Its folder has the same ownership requirement.

On Jellyfin 12.x the JavaScript and CSS are embedded in the plugin DLL and served by the plugin. The `Version` field in the settings is ignored in 12.x; the CDN copy is not used.

### Building the package
`./empacotar.sh` compiles the plugin and writes `dist/MediaBarPlus-12.0.0.zip`. To validate a package, run `./empacotar.sh --check dist/MediaBarPlus-12.0.0.zip`.

### Trending from Seerr

The Trending tab connects the bar to Seerr. Enter the Seerr address (without `/api/v1`) and an API key from Seerr > Settings > General. The key is saved on the server and is never sent back to the browser; the page only tells you whether a key is saved. The plugin asks Seerr for the current trending movies and series, keeps only titles that exist in your library, and shows them in Seerr's order. Nothing outside the library appears, and there is no request button.

The list is cached on the server for up to 24 hours and refreshed after 2 hours. If Seerr is offline, the last good list stays. When nothing matches, the bar falls back to the playlist or the library.

**Missing logos.** With Trending on and "Fetch missing logos" enabled (the default), the plugin asks Jellyfin for the logo of each matched title that has none. It only requests images that are missing and never asks Jellyfin to replace the ones that already exist. The same title is tried again after 7 days. The test button reports how many trending titles are in the library and how many already have a logo.

**Slide timing and zoom.** New installs start with a 5-second slide; a saved interval still wins. The backdrop zoom lasts the slide time plus the fade, pauses with hover, the settings panel, a trailer or a hidden tab, and is turned off when the browser asks for reduced motion.

**Layout per device.** The Layout tab sets the default layout for computers and for phones and tablets. Classic, Marquee and Plate are available on both. Jellyfin decides the device mode, so a tablet in desktop mode gets the computer default. TVs follow the computer default. Users can still pick their own layout unless "Let each user choose their own layout" is off; turning it off keeps the saved choice on the device and applies the server default until it is turned back on.

## Upcoming Features/Known Issues
If you find an issue with any of the sections or usage of the plugin, please open an issue on GitHub.

### FAQ

#### I've updated Jellyfin to latest version but I can't see the plugin available in the catalogue

The likelihood is the plugin hasn't been updated for that version of Jellyfin and the plugins are strictly 1 version compatible. Please wait until an update has been pushed. If you can see the version number in the release assets then please make an issue, but if its not in the assets, please wait. I know Jellyfin has updated, I'll update when I can.

#### I've installed the plugins and the media bar doesn't appear. How do I fix?
This is common, particularly on a fresh install. The first thing you should try is the following
1. Launch your browsers developer tools

![image](https://github.com/user-attachments/assets/e8781a69-464e-430e-a07c-5172a620ef84)

3. Open the **Network** tab across the top bar
4. Check the **Disable cache** checkbox
5. Refresh the page **while the dev tools are still open**

![image](https://github.com/user-attachments/assets/6f8c3fc7-89a3-4475-b8a6-cd4a58d51b84)

## Credits
Credits for Media Bar Plus go to @MakD for the original Media Bar, to @IAmParadox27 for the Jellyfin plugin it is based on, and to @BobHasNoSoul and @SethBacon for their influence on MakD. For full credits see the original README content below.

## Original README

<details>
  <summary>Original README.md from MakD</summary>

# Jellyfin-Media-Bar - Now with Play Now Function

<div align="center">

![jsDelivr hits (GitHub)](https://img.shields.io/jsdelivr/gh/hm/makd/Jellyfin-Media-Bar?style=for-the-badge&logo=javascript&logoColor=white&labelColor=F0DB4F&color=323330&cacheSeconds=3600)
![jsDelivr hits (Plugin)](https://img.shields.io/jsdelivr/gh/hm/IAmParadox27/jellyfin-plugin-media-bar?style=for-the-badge&logo=javascript&logoColor=white&labelColor=F0DB4F&color=435274&cacheSeconds=3600)

</div>


**IMP UPDATE — We have dropped support for the normal CSS version (for now). _(It still works, but there will be no further updates till the fullscreen mode is stabilized)_** 

The fullscreen version has a new look (in beta), and support for different screen sizes has been added. For any visual goof-ups, please open a bug report, including the device being used and whether it is encountered in portrait or landscape mode.


Thanks to the Man, the Legend [BobHasNoSoul](https://github.com/BobHasNoSoul) for his work on the [jellyfinfeatured](https://github.com/BobHasNoSoul/jellyfin-featured) and [SethBacon](https://forum.jellyfin.org/u-sethbacon) and [TedHinklater](https://github.com/tedhinklater) for their take on the [Jellyfin-Featured-Content-Bar](https://github.com/tedhinklater/Jellyfin-Featured-Content-Bar). 

Here I present my version with some code improvements, loading optimizations, and security enhancements. Works best with the [Zombie theme](https://github.com/MakD/zombie-release) (_Shameless Plug_ `@import url(https://cdn.jsdelivr.net/gh/MakD/zombie-release@latest/zombie_revived.css);`, visit the repo for more color schemes).


> <ins>**Before Installing, please take a backup of your index.html file**<ins>

<details>
<summary> Desktop Layout </summary>
  
![Jellyfin Desktop Layout](https://raw.githubusercontent.com/MakD/Jellyfin-Media-Bar/refs/heads/main/img/Jelly-Web%20-%20Fullscreen%20Mode.png)
  
</details>

<details>

<summary> Mobile Layout </summary>
  
![Jellyfin Mobile Layout](https://raw.githubusercontent.com/MakD/Jellyfin-Media-Bar/refs/heads/main/img/Jelly-Mobile-Fullscreen.png)

</details>


# Prepping the files
<details>
  
<summary>index.html</summary>

  1. Navigate to your `jellyfin-web` folder and search for the file index.html. (You can use any code editor, just remember to open it with administrator privileges.)
  2. Search for `</head>`
  3. Just before the `</head>`, plug the below code

```html
    <link rel="preconnect" href="https://fonts.googleapis.com" />
    <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin />
    <link
      rel="stylesheet"
      href="https://fonts.googleapis.com/css2?family=Archivo+Narrow:ital,wght@0,400..700;1,400..700&family=IBM+Plex+Mono:wght@400;600&display=swap"
    />
    <link rel="stylesheet" href="https://cdn.jsdelivr.net/gh/MakD/Jellyfin-Media-Bar@6/slideshowpure.css" />
    <script defer src="https://cdn.jsdelivr.net/gh/MakD/Jellyfin-Media-Bar@6/slideshowpure.js"></script>
```
</details>

<details>

<summary>Upgrading from v5</summary>

Swap your two old lines for the block above. Three things changed:

- **Fonts.** v6 uses Archivo Narrow and IBM Plex Mono. It still runs without the font links, it just falls back to Noto Sans and whatever your system uses for monospace, and it will not look right.
- **`async` became `defer`.** `defer` waits for the page to finish parsing and runs scripts in order. `async` fires whenever the download happens to land, which is less predictable.
- **`@latest` became `@6`.** `@latest` follows the newest tag, so a future v7 would land on your server without warning. `@6` keeps you on the 6.x line and still picks up fixes. If you want it frozen, pin an exact version like `@6.1.0`.

</details>

And that is it. Hard refresh your web page (CTRL+Shift+R) twice, and Profit!

# Want a Custom List to be showcased instead of random items??

> On Jellyfin 12.4 there is no editable `avatars/list.txt` inside jellyfin-web. Leave "Use physical avatars file" off and set an Avatars Playlist in the plugin settings; the plugin builds the list from that playlist. If the option is on, there is no file to read and the bar falls back to random library items.

No worries this got you covered. 

## Steps

1. Create a `list.txt` file inside your `avatars` folder.
2. Paste the item IDs you want to be showcased, one ID per line.
3. If you want to give the list a name, put a `#` in front of it so the bar skips that line.

```
# Awesome Playlist Name
ItemID1
ItemID2
ItemID3
ItemID4
ItemID5
```
The next time it loads, it will display these items.

## Filters

Pasting IDs works, but the list goes stale the moment you add something new to your library. If you would rather it kept itself up to date, use a filter line instead of an ID:

```
# Christmas
tag:Christmas
genre:Family
```

Whatever matches gets pulled in when the page loads, so you set it up once and leave it alone. Handy for seasonal stuff you would otherwise have to rebuild every year.

Keys you can use:

| Key | Matches on |
| --- | --- |
| `genre:` | Genre |
| `tag:` | Tag |
| `studio:` | Studio |
| `year:` | Release year |
| `person:` | Anyone in the cast or crew |
| `rating:` | Official rating, so PG-13, TV-MA and friends |

A few things worth knowing:

- Commas mean "or". `genre:Action, Comedy` gets you both.
- Every line is its own filter and the results get added together. Two lines will not narrow each other down, so there is no way to ask for action films that are also from 2024.
- Feel free to mix filter lines and item IDs in the same file.
- Watch your spelling. If the bar does not recognise a line it skips it and tells you why in the browser console (F12), along with the keys it was expecting.
- If nothing at all matches, you get the usual random items rather than an empty bar.

# Settings

Click the gear on the bar and pick what you want. Whatever you choose is saved in your own browser, so everyone on the server can set it up how they like without stepping on each other. Nothing to install and no files to edit.

Running the server and want to set the defaults for everybody, or stop people changing something? You can do that from `index.html`.

<details>

<summary> Server-wide defaults </summary>

Drop this in above the script tag you added earlier:

```html
<script>
  window.SlideshowConfig = {
    libraries: ["Movies", "4K Movies"],
    trailerLibraries: ["4K Movies"],
    lock: ["libraries"],
  };
</script>
```

It has to sit before the `<script defer ...>` line. Put it after and the bar has already started by the time it runs.

- `libraries` limits which libraries the bar pulls from. Use the names exactly as they show up in your sidebar. Leave it out and it uses all of them.
- `trailerLibraries` decides which of those are allowed to autoplay a trailer. Everything else gets a still backdrop. Useful if you want trailers on films but not on the kids library.
- `lock` greys those settings out in the gear panel so nobody can change them. Drop it if you only meant to set a starting point.

Any setting works in here, not just these three. Get a library name wrong and the console will tell you, listing the names it actually found, which is usually enough to spot the typo.

</details>

# Uninstall the Bar

<details>
  
<summary> Roll Back </summary>

Restore the `index.html` file / remove the lines added and you are good to go!!!

</details>


## License

[![Custom: DBAD License](https://img.shields.io/badge/License-Don't_Be_A_Dick-red)](LICENSE)


This project is licensed under a DBAD license prohibiting any commercial use or redistribution.  
All modifications must be contributed back to this repository.  
Attribution to the original author (MakD) is required in any use or derivative work.

Please take a look at the [LICENSE](LICENSE) file for full terms.

</details>
