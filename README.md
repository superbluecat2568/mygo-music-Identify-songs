# MyGo Music Song Recognition Plugin (`mygo-music-Identify-songs`)

[简体中文](./README.zh-CN.md) | English

A zero-dependency Windows song recognition plugin for [MyGo Music](https://github.com/egoist/mygo-music). It captures system audio directly via Windows **WASAPI Loopback** (or microphone input), generates Shazam-compatible acoustic fingerprints locally, and identifies tracks with cover art, metadata, history, and 30-second previews.

## Features

- **System Audio Loopback (Windows)**: Recognizes music playing from browsers, video players, games, or any desktop app without virtual audio cables or FFmpeg.
- **Microphone Recognition**: Also supports capturing from your default microphone.
- **Zero External Dependencies**: Ships with a lightweight native `.exe` helper (`bin/wasapi-shazam.exe`) compiled from pure C# (.NET Framework 4.x).
- **Recognition History & 30s Preview**: Automatically saves up to 50 recognized tracks locally and plays Shazam 30-second preview clips directly inside MyGo Music.

## Installation

### Option 1: One-Click Install

Click the deep link below while MyGo Music is installed:

`mygo-music://install-plugin?repo=superbluecat2568/mygo-music-Identify-songs`

### Option 2: Install via GitHub URL in MyGo Music

1. Open **MyGo Music** → **Settings → Plugins** (or the **Plugins** sidebar tab).
2. Click **`+`** and paste:
   `https://github.com/superbluecat2568/mygo-music-Identify-songs`

### Option 3: Manual Folder Install

1. Open **Plugins → `+` → Show Plugins Folder** in MyGo Music.
2. Create a folder (e.g. `shazam-recognize`) and copy `plugin.json`, `index.js`, and `bin/wasapi-shazam.exe` into it.
3. Restart MyGo Music or toggle the plugin in **Settings → Plugins**.

## Permissions

When enabling the plugin, grant the following permissions in **Settings → Plugins**:

- **Network**: `amp.shazam.com`, `audio-ssl.itunes.apple.com`, `*.mzstatic.com`
- **Process**: `bin/wasapi-shazam.exe` (for WASAPI audio capture and acoustic fingerprinting)

## Usage & Settings

1. Play any song on your computer.
2. Click **电脑内录识曲** (System Loopback Recognition) in the sidebar or on the plugin Home page.
3. Wait ~5 seconds for capture and matching.
4. In plugin settings, you can adjust:
   - **采样时长（秒） / Capture Duration**: `3`–`12` seconds (default `5`; `4`–`8`s recommended for most tracks).
   - **识别结果语言 / Language**: e.g. `zh-CN`, `en-US`, `ja-JP`.

## Rebuilding the Helper (Optional)

If you modify `helper/Program.cs`, rebuild `bin/wasapi-shazam.exe` on Windows using:

```powershell
.\helper\build.ps1
```
