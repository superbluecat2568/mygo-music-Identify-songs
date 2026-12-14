# MyGo Music 听歌识曲插件（Windows 内录版）

简体中文 | [English](./README.md)

为 [MyGo Music](https://github.com/egoist/mygo-music) 打造的 Windows 听歌识曲插件。无需安装虚拟声卡、FFmpeg 或其他运行库，直接通过系统 **WASAPI Loopback** 采集电脑当前正在播放的声音（亦支持麦克风收音），在本地生成 Shazam 声学指纹并识别歌名、歌手、专辑与封面。

## 功能特性

- **电脑声音内录（Windows WASAPI Loopback）**：直接识别浏览器、B站、YouTube、游戏或本地播放器中的背景音乐。
- **麦克风识曲**：支持通过默认麦克风采集周围声音进行识曲。
- **零依赖开箱即用**：内置纯 C#（.NET Framework 4.x）编译的轻量原生辅助程序 `bin/wasapi-shazam.exe`。
- **识曲历史与 30 秒原曲试听**：自动保存最近 50 条识曲记录，支持在 MyGo Music 内直接点击播放 30 秒原曲试听片段。

## 安装方法

### 方式一：一键安装（推荐）

在已安装 MyGo Music 的电脑上打开以下链接即可直接唤起安装：

`mygo-music://install-plugin?repo=superbluecat2568/mygo-music-Identify-songs`

### 方式二：通过 GitHub 仓库地址安装

1. 打开 **MyGo Music** → **设置 → 插件**（或左侧边栏 **Plugins**）。
2. 点击 **`+`**，粘贴仓库地址安装：
   `https://github.com/superbluecat2568/mygo-music-Identify-songs`

### 方式三：手动导入文件夹

1. 在 MyGo Music 中进入 **插件 → `+` → 打开插件目录（Show Plugins Folder）**。
2. 新建一个文件夹（例如 `shazam-recognize`），将 `plugin.json`、`index.js` 和 `bin/wasapi-shazam.exe` 复制进去。
3. 重启播放器或在 **设置 → 插件** 中启用 **听歌识曲**。

## 权限说明（首次启用必看）

首次启用本插件时，请在 **设置 → 插件 → 听歌识曲** 中允许以下权限：

- **网络权限**：访问 `amp.shazam.com`、`audio-ssl.itunes.apple.com`、`*.mzstatic.com`
- **进程权限**：允许执行插件自带的 `bin/wasapi-shazam.exe`（用于系统音频内录与指纹提取）

## 使用方法与设置项

1. 在电脑任意软件中播放你想识别的音乐。
2. 点击 MyGo Music 侧边栏的 **电脑内录识曲**（或在插件主页点击 **开始识别电脑声音（内录）**）。
3. 等待约 5 秒采样与识别，即可查看歌名、歌手、专辑封面及 Shazam 详情链接。
   - 点击识别出的曲目可直接播放 **30 秒原曲试听片段**；
   - 如需播放完整版，可在播放器顶部搜索栏输入歌名，通过其他已安装的音源插件播放。
4. 插件设置项说明：
   - **采样时长（秒）**：支持 `3`～`12` 秒（默认 `5` 秒，常规歌曲建议 `4`～`8` 秒；若前奏较长或环境复杂可调至 `8`～`12` 秒）。
   - **识别结果语言**：例如 `zh-CN`、`en-US`、`ja-JP`。

## 后续规划

- 接入更多音乐识别引擎 / 多音源联动，作为 Shazam 之外的可选识别源。

## 重新编译 Helper（可选）

如果你修改了 `helper/Program.cs`，可在 Windows PowerShell 中运行以下命令重新生成 `bin/wasapi-shazam.exe`：

```powershell
.\helper\build.ps1
```
