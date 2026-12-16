// Animated README showcase: the app's real screenshots in a laptop window and a phone, cross-fading screen by screen.
// Run from the repo root: node scripts/readme-showcase.mjs   (reads scripts/readme-boards.config.mjs, needs ffmpeg)
// Slides: the hero and feature boards' desktop shots in order; the phone cycles through the phones board (or the hero phone).
// Frames are rendered by Playwright at 1600x900 and encoded by ffmpeg into docs/images/showcase.gif.
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { execFileSync } from "node:child_process";
import { createRequire } from "node:module";
import { pathToFileURL } from "node:url";

const root = process.cwd();
const require = createRequire(path.join(root, process.env.TOOLS_FROM ?? "package.json"));
const { chromium } = require("@playwright/test");
const config = (await import(pathToFileURL(path.join(root, "scripts/readme-boards.config.mjs")).href)).default;
const outFile = path.join(root, config.showcase ?? "docs/images/showcase.gif");
const HOLD = 2.6,
  STEPS = 6,
  STEP = 0.05; // seconds on a screen, cross-fade frames and their length

const mime = { ".png": "image/png", ".jpg": "image/jpeg", ".svg": "image/svg+xml", ".webp": "image/webp" };
const dataUrl = (file) =>
  `data:${mime[path.extname(file).toLowerCase()]};base64,${fs.readFileSync(path.join(root, file)).toString("base64")}`;
const esc = (s = "") =>
  String(s).replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]);

const boards = config.boards ?? [];
const slides = boards
  .filter((b) => b.kind === "hero" || b.kind === "feature")
  .map((b) => ({ shot: b.desktop, title: b.kind === "hero" ? (config.overview ?? "Overview") : b.title }));
const phonesBoard = boards.find((b) => b.kind === "phones");
const heroPhone = boards.find((b) => b.kind === "hero")?.phone;
const phones = (phonesBoard?.phones ?? (heroPhone ? [heroPhone] : [])).map((p) => p.file ?? p);
const withPhone = phones.length > 0;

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
 border:1px solid ${p.border};border-radius:999px;padding:8px 16px;background:${p.chip};display:flex;align-items:center}
.tag i{display:inline-block;width:8px;height:8px;border-radius:50%;background:${p.dot ?? p.accent};margin-right:9px;box-shadow:0 0 10px ${p.dot ?? p.accent}}
.tag .t{position:relative;display:inline-grid}
.tag .t span{grid-area:1/1;white-space:nowrap}
.tag .t b{color:${p.text};font-weight:600}
.win{position:absolute;border-radius:13px;overflow:hidden;border:1px solid ${p.frame};background:${p.surface};
 box-shadow:0 40px 100px rgba(0,0,0,.6),0 0 0 1px ${p.ring},0 0 70px ${p.ring}}
.bar{height:38px;display:flex;align-items:center;gap:8px;padding:0 15px;background:${p.chrome};border-bottom:1px solid ${p.border};position:relative}
.bar i{width:11px;height:11px;border-radius:50%}
.bar i:nth-child(1){background:#ff5f57}.bar i:nth-child(2){background:#febc2e}.bar i:nth-child(3){background:#28c840}
.url{position:absolute;left:50%;transform:translateX(-50%);font-size:12.5px;color:${p.muted};background:${p.urlbg};border-radius:7px;padding:5px 48px;white-space:nowrap}
.stack{position:relative}
.stack img{display:block;width:100%}
.stack img+img{position:absolute;inset:0}
.phone{position:absolute;border-radius:50px;padding:11px;background:linear-gradient(145deg,#454c60,#161a24 42%,#2c3242);
 box-shadow:0 40px 90px rgba(0,0,0,.65),inset 0 0 0 1.5px #565e75}
.scr{border-radius:39px;overflow:hidden;position:relative;background:#000;display:flex;flex-direction:column}
.scr:after{content:"";position:absolute;top:11px;left:50%;transform:translateX(-50%);width:31%;height:25px;border-radius:16px;background:#000}
.sb{height:47px;flex:none;display:flex;align-items:center;justify-content:space-between;padding:5px 27px 0 32px;font:600 15px system-ui,"Segoe UI",sans-serif}
.sb s{text-decoration:none;display:flex;gap:5px;align-items:center}
.sb s em{display:inline-block;width:22px;height:11px;border:1.5px solid currentColor;border-radius:3px;position:relative}
.sb s em:after{content:"";position:absolute;inset:1.5px;right:4px;background:currentColor;border-radius:1px}
.scr .stack{flex:1;min-height:0;overflow:hidden}
.scr .stack img{height:100%;object-fit:cover;object-position:top}
.dots{position:absolute;left:0;right:0;bottom:16px;display:flex;justify-content:center;gap:9px}
.dots i{width:7px;height:7px;border-radius:50%;background:${p.border}}
.dots i.on{background:${p.accent};box-shadow:0 0 8px ${p.accent}}
`;

const ww = config.showcaseWidth ?? 1100;
const html = `<!DOCTYPE html><html><head><meta charset="utf-8"><style>${css}</style></head><body>
<div class="brand"><img src="${dataUrl(config.logo)}" alt=""><div><b>${esc(config.name)}</b><span>${esc(config.tagline ?? "")}</span></div></div>
<div class="tag"><i></i><div class="t"><span id="t0"></span><span id="t1"></span></div></div>
<div class="win" style="${withPhone ? `left:70px;top:136px;width:${ww}px` : `left:${(1600 - ww) / 2}px;top:136px;width:${ww}px`}">
 <div class="bar"><i></i><i></i><i></i><div class="url">${esc(config.url)}</div></div>
 <div class="stack"><img id="d0" alt=""><img id="d1" alt=""></div></div>
${
  withPhone
    ? `<div class="phone" style="left:1226px;top:196px;width:306px"><div class="scr" style="height:640px">
 <div class="sb" style="background:${p.phoneBar};color:${p.phoneBarText ?? p.text}"><span>9:41</span><s>&#9650;&#9650;&#9650;<em></em></s></div>
 <div class="stack"><img id="m0" alt=""><img id="m1" alt=""></div></div></div>`
    : ""
}
<div class="dots">${slides.map(() => "<i></i>").join("")}</div>
</body></html>`;

const label = (i) =>
  `${String(i + 1).padStart(2, "0")} / ${String(slides.length).padStart(2, "0")} · <b>${esc(slides[i].title)}</b>`;
const frames = fs.mkdtempSync(path.join(os.tmpdir(), "showcase-"));
const browser = await chromium.launch().catch(() => chromium.launch({ channel: "chrome" }));
const page = await browser.newPage({ viewport: { width: 1600, height: 900 }, deviceScaleFactor: 1 });
await page.setContent(html, { waitUntil: "load" });
await page.evaluate(() => globalThis.document.fonts.ready);

const desk = slides.map((s) => dataUrl(s.shot));
const mob = phones.map(dataUrl);
const list = [];
let n = 0;
const shoot = async (dur) => {
  const f = path.join(frames, `f${String(n++).padStart(4, "0")}.png`);
  await page.screenshot({ path: f, type: "png" });
  list.push(`file '${f.replaceAll("\\", "/")}'\nduration ${dur}`);
};
for (let i = 0; i < slides.length; i++) {
  const j = (i + 1) % slides.length;
  await page.evaluate(
    ({ a, b, ma, mb, ta, tb, i }) => {
      const $ = (id) => globalThis.document.getElementById(id);
      $("d0").src = a;
      $("d1").src = b;
      $("d1").style.opacity = 0;
      if ($("m0")) {
        $("m0").src = ma;
        $("m1").src = mb;
        $("m1").style.opacity = 0;
      }
      $("t0").innerHTML = ta;
      $("t1").innerHTML = tb;
      $("t0").style.opacity = 1;
      $("t1").style.opacity = 0;
      globalThis.document.querySelectorAll(".dots i").forEach((d, k) => d.classList.toggle("on", k === i));
    },
    { a: desk[i], b: desk[j], ma: mob[i % mob.length], mb: mob[j % mob.length], ta: label(i), tb: label(j), i },
  );
  await page.evaluate(() => Promise.all([...globalThis.document.images].map((im) => im.decode().catch(() => {}))));
  await shoot(HOLD);
  const phoneChanges = mob.length > 1 && i % mob.length !== j % mob.length;
  for (let s = 1; s <= STEPS; s++) {
    const t = s / (STEPS + 1),
      e = t * t * (3 - 2 * t);
    await page.evaluate(
      ({ e, pc }) => {
        const $ = (id) => globalThis.document.getElementById(id);
        $("d1").style.opacity = e;
        if ($("m1") && pc) $("m1").style.opacity = e;
        $("t0").style.opacity = 1 - e;
        $("t1").style.opacity = e;
      },
      { e, pc: phoneChanges },
    );
    await shoot(STEP);
  }
}
await browser.close();
list.push(list.at(-1).split("\n")[0]); // the concat demuxer needs the last file twice
const listFile = path.join(frames, "list.txt");
fs.writeFileSync(listFile, list.join("\n") + "\n");
fs.mkdirSync(path.dirname(outFile), { recursive: true });
execFileSync(
  "ffmpeg",
  [
    "-y",
    "-loglevel",
    "error",
    "-f",
    "concat",
    "-safe",
    "0",
    "-i",
    listFile,
    "-filter_complex",
    "split[a][b];[a]palettegen=max_colors=256:stats_mode=full[p];[b][p]paletteuse=dither=sierra2_4a:diff_mode=rectangle",
    "-loop",
    "0",
    outFile,
  ],
  { stdio: "inherit" },
);
fs.rmSync(frames, { recursive: true, force: true });
console.log(
  "showcase",
  path.relative(root, outFile),
  `${(fs.statSync(outFile).size / 1048576).toFixed(1)} MB`,
  `${n} frames`,
);
