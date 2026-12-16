// Presentation boards for the README: real screenshots in device frames on a background in the app's palette.
// Run from the repo root: node scripts/readme-boards.mjs   (reads scripts/readme-boards.config.mjs)
// Boards are rendered by Playwright at 1600x900 CSS px, scale 1.5 (2400x1350 PNG), into docs/images/boards/.
import fs from "node:fs";
import path from "node:path";
import { createRequire } from "node:module";
import { pathToFileURL } from "node:url";

const root = process.cwd();
const require = createRequire(path.join(root, process.env.TOOLS_FROM ?? "package.json"));
const { chromium } = require("@playwright/test");
const config = (await import(pathToFileURL(path.join(root, "scripts/readme-boards.config.mjs")).href)).default;
const out = path.join(root, config.out ?? "docs/images/boards");
fs.mkdirSync(out, { recursive: true });

const mime = {
  ".png": "image/png",
  ".jpg": "image/jpeg",
  ".jpeg": "image/jpeg",
  ".svg": "image/svg+xml",
  ".webp": "image/webp",
};
const dataUrl = (file) =>
  `data:${mime[path.extname(file).toLowerCase()]};base64,${fs.readFileSync(path.join(root, file)).toString("base64")}`;
const esc = (s = "") =>
  String(s).replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]);

const p = config.palette;
const css = `
*{box-sizing:border-box;margin:0}
html,body{width:1600px;height:900px;overflow:hidden}
body{font-family:${config.font ?? 'Inter,"Segoe UI Variable Display","Segoe UI",system-ui,sans-serif'};color:${p.text};position:relative;
 background:radial-gradient(1000px 560px at 80% 12%,${p.glow1},transparent 62%),radial-gradient(760px 520px at 6% 104%,${p.glow2},transparent 62%),${p.bg}}
body:before{content:"";position:absolute;inset:0;background-image:linear-gradient(${p.grid} 1px,transparent 1px),linear-gradient(90deg,${p.grid} 1px,transparent 1px);
 background-size:64px 64px;-webkit-mask-image:radial-gradient(ellipse at center,#000 35%,transparent 85%)}
.brand{position:absolute;left:58px;top:44px;display:flex;gap:15px;align-items:center}
.brand img{width:44px;height:44px}
.brand b{display:block;font-size:31px;font-weight:700;letter-spacing:-.4px}
.brand span{display:block;font-size:17px;color:${p.muted};margin-top:2px}
.tag{position:absolute;right:58px;top:54px;font-size:14px;color:${p.muted};letter-spacing:.14em;text-transform:uppercase;
 border:1px solid ${p.border};border-radius:999px;padding:8px 16px;background:${p.chip}}
.tag i{display:inline-block;width:8px;height:8px;border-radius:50%;background:${p.dot ?? p.accent};margin-right:9px;box-shadow:0 0 10px ${p.dot ?? p.accent}}
.win{position:absolute;border-radius:13px;overflow:hidden;border:1px solid ${p.frame};background:${p.surface};
 box-shadow:0 40px 100px rgba(0,0,0,.6),0 0 0 1px ${p.ring},0 0 70px ${p.ring}}
.bar{height:38px;display:flex;align-items:center;gap:8px;padding:0 15px;background:${p.chrome};border-bottom:1px solid ${p.border};position:relative}
.bar i{width:11px;height:11px;border-radius:50%}
.bar i:nth-child(1){background:#ff5f57}.bar i:nth-child(2){background:#febc2e}.bar i:nth-child(3){background:#28c840}
.url{position:absolute;left:50%;transform:translateX(-50%);font-size:12.5px;color:${p.muted};background:${p.urlbg};border-radius:7px;padding:5px 48px;white-space:nowrap}
.win img{display:block;width:100%}
.phone{position:absolute;border-radius:50px;padding:11px;background:linear-gradient(145deg,#454c60,#161a24 42%,#2c3242);
 box-shadow:0 40px 90px rgba(0,0,0,.65),inset 0 0 0 1.5px #565e75}
.scr{border-radius:39px;overflow:hidden;position:relative;background:#000;display:flex;flex-direction:column}
.scr:after{content:"";position:absolute;top:11px;left:50%;transform:translateX(-50%);width:31%;height:25px;border-radius:16px;background:#000}
.sb{height:47px;flex:none;display:flex;align-items:center;justify-content:space-between;padding:5px 27px 0 32px;font:600 15px system-ui,"Segoe UI",sans-serif}
.sb s{text-decoration:none;display:flex;gap:5px;align-items:center}
.sb s em{display:inline-block;width:22px;height:11px;border:1.5px solid currentColor;border-radius:3px;position:relative}
.sb s em:after{content:"";position:absolute;inset:1.5px;right:4px;background:currentColor;border-radius:1px}
.scr img{display:block;width:100%;flex:1;min-height:0;object-fit:cover;object-position:top}
.cap{position:absolute;font-size:15px;letter-spacing:.18em;color:${p.muted};text-transform:uppercase;text-align:center}
.cap b{color:${p.text};font-weight:600}
`;

const brand = (title, subtitle) =>
  `<div class="brand"><img src="${dataUrl(config.logo)}" alt=""><div><b>${esc(title)}</b><span>${esc(subtitle)}</span></div></div>`;
const win = (shot, style) =>
  `<div class="win" style="${style}"><div class="bar"><i></i><i></i><i></i><div class="url">${esc(config.url)}</div></div><img src="${dataUrl(shot)}" alt=""></div>`;
const phone = (shot, style, height) =>
  `<div class="phone" style="${style}"><div class="scr" style="height:${height}px"><div class="sb" style="background:${p.phoneBar};color:${p.phoneBarText ?? p.text}"><span>9:41</span><s>&#9650;&#9650;&#9650;<em></em></s></div><img src="${dataUrl(shot.file ?? shot)}" alt="" style="object-position:${shot.position ?? "top"}"></div></div>`;

const kinds = {
  // laptop window on the left, phone overlapping on the right (no phone: the window is centred)
  hero: (b) =>
    brand(config.name, b.subtitle ?? config.tagline) +
    (config.chips ? `<div class="tag"><i></i>${esc(config.chips)}</div>` : "") +
    win(
      b.desktop,
      b.phone
        ? "left:58px;top:150px;width:1150px"
        : `left:${(1600 - (b.width ?? 1150)) / 2}px;top:150px;width:${b.width ?? 1150}px`,
    ) +
    (b.phone ? phone(b.phone, "left:1238px;top:232px;width:306px", 640) : ""),
  // one window, a title and a counter
  feature: (b) =>
    brand(b.title, b.subtitle) +
    (b.index ? `<div class="tag">${esc(b.index)}</div>` : "") +
    win(b.desktop, `left:${(1600 - (b.width ?? 1300)) / 2}px;top:142px;width:${b.width ?? 1300}px`),
  // two or three phones with captions
  phones: (b) => {
    const n = b.phones.length,
      w = 322,
      gap = n === 2 ? 120 : 92,
      left = (1600 - (n * w + (n - 1) * gap)) / 2;
    return (
      brand(b.title ?? `${config.name} on a phone`, b.subtitle) +
      b.phones
        .map((ph, i) => phone(ph, `left:${left + i * (w + gap)}px;top:${i % 2 ? 136 : 152}px;width:${w}px`, 650))
        .join("") +
      b.phones
        .map(
          (ph, i) =>
            `<div class="cap" style="left:${left + i * (w + gap)}px;width:${w}px;top:846px">${String(i + 1).padStart(2, "0")} — <b>${esc(ph.label)}</b></div>`,
        )
        .join("")
    );
  },
};

const browser = await chromium.launch().catch(() => chromium.launch({ channel: "chrome" }));
const page = await browser.newPage({ viewport: { width: 1600, height: 900 }, deviceScaleFactor: config.scale ?? 1.5 });
for (const b of config.boards) {
  await page.setContent(
    `<!DOCTYPE html><html><head><meta charset="utf-8"><style>${css}</style></head><body>${kinds[b.kind](b)}</body></html>`,
    { waitUntil: "load" },
  );
  await page.evaluate(() => globalThis.document.fonts.ready);
  const file = path.join(out, `${b.name}.png`);
  await page.screenshot({ path: file, type: "png" });
  console.log("board", path.relative(root, file));
}
await browser.close();
