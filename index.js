const HISTORY_KEY = "history";
const MAX_HISTORY = 50;
const HELPER_PATH = "bin/wasapi-shazam.exe";

function clampDuration(raw) {
  const n = Number.parseInt(String(raw ?? "5").trim(), 10);
  if (!Number.isFinite(n)) return 5;
  return Math.max(3, Math.min(12, n));
}

function getLanguage() {
  const lang = String(host.setting("language") ?? "").trim();
  if (lang) return lang;
  const hostLang = typeof host.language === "function" ? String(host.language() ?? "").trim() : "";
  return hostLang || "zh-CN";
}

function randomUuid() {
  if (typeof crypto !== "undefined" && typeof crypto.randomUUID === "function") {
    return crypto.randomUUID().toUpperCase();
  }
  const hex = () => Math.floor(Math.random() * 0x10000).toString(16).padStart(4, "0").toUpperCase();
  return `${hex()}${hex()}-${hex()}-4${hex().slice(1)}-8${hex().slice(1)}-${hex()}${hex()}${hex()}`;
}

async function readHistory() {
  const data = await host.storage.get(HISTORY_KEY);
  return Array.isArray(data) ? data : [];
}

async function saveToHistory(entry) {
  const existing = await readHistory();
  const filtered = existing.filter((item) => item && item.id !== entry.id);
  const updated = [entry, ...filtered].slice(0, MAX_HISTORY);
  await host.storage.set(HISTORY_KEY, updated);
  return updated;
}

function toTrack(entry, albumOverride) {
  const artistName = entry.artist || "未知歌手";
  const albumName = albumOverride || entry.album || "Shazam 识曲";
  return {
    id: String(entry.id),
    name: String(entry.title || "未知歌曲"),
    artists: [{ id: artistName, name: artistName }],
    album: {
      id: `${entry.id}:album`,
      name: albumName,
      imageUrl: entry.imageUrl || undefined,
    },
    duration: Number(entry.duration) || 30000,
    url: entry.shazamUrl || undefined,
  };
}

function formatRecognizedTime(ts) {
  if (!ts) return "";
  try {
    return new Date(ts).toLocaleString("zh-CN", { hour12: false });
  } catch {
    return "";
  }
}

async function runHelperCapture(source, duration) {
  if (host.platform && host.platform !== "windows") {
    throw new Error(`当前平台 (${host.platform}) 暂不支持 Windows WASAPI 内录，请在 Windows 上使用。`);
  }

  let proc;
  try {
    proc = await host.spawn(HELPER_PATH, ["--source", source, "--duration", String(duration)]);
  } catch (err) {
    const msg = err && err.message ? err.message : String(err);
    throw new Error(`无法启动音频采集程序（请确认已在「设置 -> 插件」中授予本插件执行外部程序的权限）：${msg}`);
  }

  const lines = [];
  while (true) {
    const line = await proc.readLine();
    if (line === null || line === undefined || line === "") {
      break;
    }
    lines.push(String(line));
  }

  const exitCode = typeof proc.wait === "function" ? await proc.wait() : 0;
  const stderr = typeof proc.errorOutput === "function" ? await proc.errorOutput() : "";
  const rawOutput = lines.join("\n").trim();

  if (!rawOutput) {
    throw new Error(`音频采集程序未返回结果（退出码 ${exitCode}）：${stderr || "请检查系统音频设备"}`);
  }

  let parsed;
  try {
    parsed = JSON.parse(rawOutput);
  } catch {
    throw new Error(`音频采集输出解析失败：${rawOutput}`);
  }

  if (!parsed.ok) {
    throw new Error(parsed.error || "音频采集失败");
  }

  return parsed;
}

async function queryShazam(signatureResult, language) {
  const uuid1 = randomUuid();
  const uuid2 = randomUuid();
  const country = language.includes("-") ? language.split("-")[1].toUpperCase() : "US";
  const url =
    `https://amp.shazam.com/discovery/v5/${encodeURIComponent(language)}/${encodeURIComponent(country)}/iphone/-/tag/${uuid1}/${uuid2}` +
    "?sync=true&webv3=true&sampling=true&connected=&shazamapiversion=v3&sharehub=true&hubv5minorversion=v5.1&hidelb=true&video=v3";

  const payload = {
    timezone: "Europe/Paris",
    signature: {
      uri: signatureResult.uri,
      samplems: signatureResult.sampleMs,
    },
    timestamp: Date.now(),
    context: {},
    geolocation: {},
  };

  const res = await fetch(url, {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      "User-Agent": "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1",
      "X-Shazam-Platform": "IPHONE",
      "X-Shazam-AppVersion": "14.1.0",
      Accept: "*/*",
      "Accept-Language": language,
    },
    body: JSON.stringify(payload),
  });

  if (!res.ok) {
    const errText = await res.text().catch(() => "");
    throw new Error(`Shazam 接口请求失败（HTTP ${res.status}）：${errText.slice(0, 120) || "请检查网络或代理设置"}`);
  }

  return await res.json();
}

function parseShazamTrack(data) {
  if (!data || !data.track) {
    return null;
  }

  const t = data.track;
  let album = "";
  if (Array.isArray(t.sections)) {
    const songSection = t.sections.find((s) => s && s.type === "SONG");
    if (songSection && Array.isArray(songSection.metadata)) {
      const albumMeta = songSection.metadata.find((m) => m && /album|专辑/i.test(String(m.title || "")));
      if (albumMeta && albumMeta.text) {
        album = String(albumMeta.text);
      }
    }
  }

  let previewUrl = "";
  if (t.hub && Array.isArray(t.hub.actions)) {
    const uriAction = t.hub.actions.find((a) => a && a.type === "uri" && a.uri);
    if (uriAction) {
      previewUrl = String(uriAction.uri);
    }
  }

  const imageUrl = (t.images && (t.images.coverarthq || t.images.coverart)) || "";

  return {
    id: String(t.key || `${t.title}-${t.subtitle}`),
    title: String(t.title || "未知歌曲"),
    artist: String(t.subtitle || "未知歌手"),
    album,
    duration: 30000,
    imageUrl,
    previewUrl,
    shazamUrl: t.url ? String(t.url) : "",
    recognizedAt: Date.now(),
  };
}

function buildActionLinks() {
  const nonce = Date.now();
  return [
    {
      title: "开始识别电脑声音（内录）",
      subtitle: "录制当前电脑正在播放的音频并自动识曲",
      page: `recognize-loopback:${nonce}`,
    },
    {
      title: "通过麦克风识曲",
      subtitle: "使用默认麦克风收音并识别周围音乐",
      page: `recognize-mic:${nonce}`,
    },
    {
      title: "查看识曲历史",
      subtitle: "浏览并回放已识别过的歌曲记录",
      page: "history",
    },
  ];
}

export async function home() {
  const history = await readHistory();
  const sections = [
    {
      title: "快速识曲",
      links: buildActionLinks(),
    },
  ];

  if (history.length > 0) {
    sections.push({
      title: "最近识别",
      tracks: history.slice(0, 10).map((item) => toTrack(item)),
    });
  }

  return {
    title: "听歌识曲",
    subtitle: "Windows 电脑内录 & 麦克风识曲（基于 Shazam 指纹）",
    description:
      "播放任意网页、视频或游戏中的音乐后，点击「开始识别电脑声音（内录）」，等待约 5 秒即可识别歌名与歌手。",
    sections,
  };
}

async function handleRecognize(source) {
  const isLoopback = source === "loopback";
  const label = isLoopback ? "电脑内录识曲" : "麦克风识曲";
  const duration = clampDuration(host.setting("duration"));
  const language = getLanguage();

  try {
    const capture = await runHelperCapture(source, duration);

    if (!capture.uri || capture.sampleMs < 1500 || capture.rms < 0.0005) {
      return {
        title: `${label} · 未检测到声音`,
        subtitle: isLoopback
          ? "当前电脑没有正在播放的音频，或音量过低"
          : "麦克风未采集到有效声音",
        description: isLoopback
          ? "请先在浏览器、视频播放器或其他应用中播放音乐，再点击下方重试。"
          : "请检查默认麦克风是否静音或距离音源过远，然后点击下方重试。",
        sections: [
          {
            title: "重试",
            links: buildActionLinks(),
          },
        ],
      };
    }

    const shazamRes = await queryShazam(capture, language);
    const entry = parseShazamTrack(shazamRes);

    if (!entry) {
      return {
        title: `${label} · 未能匹配歌曲`,
        subtitle: `已采集 ${(capture.sampleMs / 1000).toFixed(1)} 秒（${capture.sampleRate}Hz/${capture.channels}ch，RMS=${capture.rms}，特征点=${capture.peakCount}）`,
        description: "Shazam 曲库暂未匹配到该片段。建议等待歌曲进入人声或主旋律高潮部分后重试，或在插件设置中调大采样时长（如 7~8 秒）。",
        sections: [
          {
            title: "再试一次",
            links: buildActionLinks(),
          },
        ],
      };
    }

    await saveToHistory(entry);

    const links = [
      {
        title: "再识别一首（电脑内录）",
        subtitle: "重新录制当前电脑播放的声音",
        page: `recognize-loopback:${Date.now()}`,
      },
      {
        title: "查看全部识曲历史",
        subtitle: `当前已保存记录`,
        page: "history",
      },
    ];

    if (entry.shazamUrl) {
      links.unshift({
        title: "在浏览器中查看 Shazam 详情",
        subtitle: entry.shazamUrl,
        page: `open:${entry.id}`,
      });
    }

    return {
      title: entry.title,
      subtitle: `${entry.artist}${entry.album ? ` · ${entry.album}` : ""}`,
      imageUrl: entry.imageUrl || undefined,
      description: entry.previewUrl
        ? "识别成功！可直接点击下方曲目播放 30 秒原曲试听片段，或在全局搜索栏搜索歌名播放完整版。"
        : "识别成功！可在全局搜索栏搜索歌名以通过其他音源播放完整版。",
      sections: [
        {
          title: "识别结果",
          tracks: [toTrack(entry)],
        },
        {
          title: "后续操作",
          links,
        },
      ],
    };
  } catch (err) {
    const message = err && err.message ? err.message : String(err);
    return {
      title: `${label} · 出错了`,
      subtitle: message,
      description: "如果是首次使用，请确认已在「设置 -> 插件 -> 听歌识曲」中允许执行辅助程序和网络访问。",
      sections: [
        {
          title: "操作",
          links: buildActionLinks(),
        },
      ],
    };
  }
}

export async function browse({ page }) {
  if (page === "recognize-loopback" || (typeof page === "string" && page.startsWith("recognize-loopback:"))) {
    return handleRecognize("loopback");
  }

  if (page === "recognize-mic" || (typeof page === "string" && page.startsWith("recognize-mic:"))) {
    return handleRecognize("mic");
  }

  if (page === "clear-history") {
    await host.storage.set(HISTORY_KEY, []);
    return {
      title: "识曲历史已清空",
      subtitle: "所有本地识曲记录已删除",
      sections: [
        {
          title: "操作",
          links: buildActionLinks(),
        },
      ],
    };
  }

  if (typeof page === "string" && page.startsWith("open:")) {
    const id = page.slice("open:".length);
    const history = await readHistory();
    const entry = history.find((item) => item && item.id === id);
    if (entry && entry.shazamUrl && typeof host.openURL === "function") {
      host.openURL(entry.shazamUrl);
    }
    return {
      title: entry ? entry.title : "详情",
      subtitle: entry ? `${entry.artist} · 已尝试在默认浏览器打开详情页` : "未找到该记录",
      imageUrl: entry && entry.imageUrl ? entry.imageUrl : undefined,
      sections: [
        {
          title: "识曲结果",
          tracks: entry ? [toTrack(entry)] : [],
          links: buildActionLinks(),
        },
      ],
    };
  }

  if (page === "history") {
    const history = await readHistory();
    const sections = [];

    if (history.length > 0) {
      sections.push({
        title: `已保存 ${history.length} 首`,
        tracks: history.map((item) => {
          const timeStr = formatRecognizedTime(item.recognizedAt);
          const albumLabel = item.album ? `${item.album} · ${timeStr}` : timeStr;
          return toTrack(item, albumLabel);
        }),
      });
      sections.push({
        title: "管理",
        links: [
          {
            title: "清空识曲历史",
            subtitle: "删除本地保存的所有识曲记录",
            page: "clear-history",
          },
        ],
      });
    } else {
      sections.push({
        title: "暂无识曲记录",
        links: buildActionLinks(),
      });
    }

    return {
      title: "识曲历史",
      subtitle: "点击曲目可播放 30 秒原曲试听（如有）",
      sections,
    };
  }

  return home();
}

export async function stream({ id }) {
  const history = await readHistory();
  const entry = history.find((item) => item && item.id === id);
  if (!entry || !entry.previewUrl) {
    throw new Error("该歌曲暂无 Shazam 试听片段，请在播放器顶部搜索歌名并使用其他音源播放完整版。");
  }
  return {
    url: entry.previewUrl,
    type: "m4a",
  };
}

export async function search({ query, kind = "tracks", offset = 0 }) {
  if (kind !== "tracks" || offset > 0) {
    return { [kind]: [], more: false };
  }
  const q = String(query || "").trim().toLowerCase();
  const history = await readHistory();
  const matched = q
    ? history.filter(
        (item) =>
          item &&
          ((item.title && item.title.toLowerCase().includes(q)) ||
            (item.artist && item.artist.toLowerCase().includes(q)) ||
            (item.album && item.album.toLowerCase().includes(q)))
      )
    : history;

  return {
    tracks: matched.map((item) => toTrack(item)),
    more: false,
  };
}
