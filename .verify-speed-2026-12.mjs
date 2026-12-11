// 2026-12 の速度の点検(docs/調査記録/点検-速度2026-12.md)で入れた変更を固定する。ポートは8232。
//   (S1) 設定画面が、CodeMirror本体(約400KB)を静的に読み込んでいない
//   (S2) 設定画面: スタートアップ登録の食い違いの説明が、設定がオンで食い違うときだけ出る
//   (S3) 設定画面: フォント一覧が空のまま届いても動き、あとから届く fonts-ready で選べるようになる。
//        一覧の各項目を各書体で表示しない(開いた瞬間に数百フォントを読まない)
//   (S4) 設定画面: 描いたあとの最初のフレームで settings-painted を送る(開く操作から描画までの計測用)
//   (S5) 本体: 枠だけ先に見せる(skeleton-ready を ready より先に送る。本文のエリアは本文が届くまで見えなくする。
//        visibility:hidden にすると描画とフォーカスの順序が変わるので opacity:0。S7 で固定)
//   (S6) 本体: pandoc-detected / fonts-ready を受けてもエラーにならない
import pw from "playwright";
import fs from "node:fs";
import path from "node:path";
const { chromium } = pw;
const PORT = 8232;
const BASE = `http://localhost:${PORT}`;
let ng = 0;
const ok = (label, cond, detail) => {
  console.log(`${cond ? "OK  " : "NG  "} ${label}${cond || detail === undefined ? "" : `\n     実際: ${JSON.stringify(detail)}`}`);
  if (!cond) ng++;
};

// ---- (S1) dist の静的な import の連鎖の大きさ ----
{
  const dist = path.resolve("dist");
  const closure = (entry) => {
    const seen = new Set(); const stack = [entry];
    while (stack.length) {
      const f = stack.pop(); if (seen.has(f)) continue; seen.add(f);
      const src = fs.readFileSync(path.join(dist, f), "utf8");
      for (const m of src.matchAll(/(?:from|import)\s*"\.\/([^"]+\.js)"/g)) stack.push(m[1]);
    }
    let total = 0; for (const f of seen) total += fs.statSync(path.join(dist, f)).size;
    return { files: [...seen], kb: Math.round(total / 1024) };
  };
  const settings = closure("settings-entry.js");
  // CodeMirror本体(@codemirror/view)にしか無い文字列が、設定画面の静的な読み込みに入っていないこと
  const withView = settings.files.filter((f) => fs.readFileSync(path.join(dist, f), "utf8").includes("cm-scroller"));
  ok(`(S1) 設定画面の静的な読み込みに、CodeMirror本体(@codemirror/view)が入っていない`, withView.length === 0, withView);
}

const browser = await chromium.launch();
const errors = [];
function installMockBridge() {
  const listeners = [];
  window.__sent = [];
  window.__order = [];
  window.chrome = {
    webview: {
      postMessage: (m) => {
        window.__sent.push(m);
        window.__order.push({
          type: m.type,
          boot: document.documentElement.getAttribute("data-boot"),
          hostOpacity: (() => { const h = document.getElementById("cm-host"); return h ? getComputedStyle(h).opacity : null; })(),
        });
      },
      addEventListener: (_t, fn) => listeners.push(fn),
    },
  };
  window.__reply = (data) => listeners.forEach((fn) => fn({ data }));
}
const newPage = async (label) => {
  const page = await browser.newPage({ viewport: { width: 1100, height: 760 } });
  page.on("pageerror", (e) => errors.push(`${label}: ${String(e.stack || e)}`));
  page.on("console", (m) => { if (m.type() === "error") errors.push(`console(${label}): ${m.text()}`); });
  await page.addInitScript(installMockBridge);
  return page;
};

// ---- 設定画面 ----
const SETTINGS = { type: "settings", theme: "light", lightTheme: "default", darkTheme: "default", preloadOnStartup: true,
  startupRegistrationNote: "別の場所の Pane.exe が登録されています。", installedFonts: [], monospaceFonts: [] };
{
  const page = await newPage("settings");
  await page.goto(`${BASE}/settings-window.html`);
  await page.waitForTimeout(500);
  await page.evaluate((m) => window.__reply(m), SETTINGS);
  await page.waitForTimeout(300);
  const note = await page.$eval(".settings-startup-warn", (e) => e.textContent).catch(() => null);
  ok("(S2) 設定がオンで登録が食い違うとき、理由が出る", !!note && note.includes("別の場所"), note);

  await page.evaluate((m) => window.__reply({ ...m, startupRegistrationNote: "" }), SETTINGS);
  await page.waitForTimeout(200);
  ok("(S2) 食い違いが無ければ、理由は出ない", (await page.$(".settings-startup-warn")) === null);

  await page.evaluate((m) => window.__reply({ ...m, preloadOnStartup: false }), SETTINGS);
  await page.waitForTimeout(200);
  ok("(S2) 設定がオフなら、食い違っていても理由は出ない", (await page.$(".settings-startup-warn")) === null);

  // (S4) 描いたあとの最初のフレームで settings-painted
  const painted = await page.evaluate(() => window.__sent.filter((m) => m.type === "settings-painted").length);
  ok(`(S4) settings を描いたあと、settings-painted を送る(${painted}回)`, painted >= 1);

  // (S3) フォント: 空のまま届いても外観が描ける → fonts-ready で選べるようになる
  await page.click('.settings-nav-item[data-cat="appearance"]');
  await page.waitForTimeout(200);
  const before = await page.evaluate(() => ({
    select: !!document.querySelector('select[data-field="editorFontFamily"]'),
    input: !!document.querySelector('input[data-field="editorFontFamily"]'),
  }));
  ok("(S3) フォント一覧が空のとき、外観はテキスト入力で描かれる(エラーにならない)", !before.select && before.input, before);
  await page.evaluate(() => window.__reply({ type: "fonts-ready", installedFonts: ["Yu Gothic UI", "Meiryo", "Arial"], monospaceFonts: ["Consolas"] }));
  await page.waitForTimeout(300);
  const after = await page.evaluate(() => {
    const sel = document.querySelector('select[data-field="editorFontFamily"]');
    const opts = sel ? [...sel.options] : [];
    return { select: !!sel, count: opts.length, styled: opts.filter((o) => o.hasAttribute("style")).length,
      mono: document.querySelector('select[data-field="editorMonospaceFontFamily"]')?.options.length ?? 0 };
  });
  ok(`(S3) fonts-ready のあと、フォントの一覧から選べる(${after.count}件、等幅${after.mono}件)`, after.select && after.count >= 4 && after.mono >= 2, after);
  ok(`(S3) 一覧の各項目を各書体で表示しない(style属性つきの項目が${after.styled}件)`, after.styled === 0);
  await page.close();
}

// ---- 本体 ----
{
  const page = await newPage("main");
  await page.goto(`${BASE}/index.html`);
  await page.waitForFunction(() => window.__sent.some((m) => m.type === "ready"), null, { timeout: 15000 });
  const order = await page.evaluate(() => window.__order);
  const idx = (t) => order.findIndex((o) => o.type === t);
  ok(`(S5) skeleton-ready を ready より先に送る(${idx("skeleton-ready")} < ${idx("ready")})`, idx("skeleton-ready") >= 0 && idx("skeleton-ready") < idx("ready"));
  const skel = order[idx("skeleton-ready")];
  ok(`(S5) 枠だけ見せるあいだ、本文のエリアは見えない(data-boot=${skel?.boot}, opacity=${skel?.hostOpacity})`,
    skel?.boot === "pending" && skel?.hostOpacity === "0", skel);
  ok("(S5) この時点では initial-render-ready を送っていない(本文が届いていない)", idx("initial-render-ready") === -1);

  // C#役: 設定と文書を返す → initial-render-ready を送り、本文のエリアが見える
  await page.evaluate(() => {
    window.__reply({ type: "apply-settings", theme: "light", lightTheme: "default", darkTheme: "default" });
    window.__reply({ type: "new-document", name: "無題", encoding: "UTF-8", lineEnding: "CRLF" });
  });
  await page.waitForTimeout(400);
  const done = await page.evaluate(() => ({
    sent: window.__sent.some((m) => m.type === "initial-render-ready"),
    boot: document.documentElement.getAttribute("data-boot"),
    opacity: getComputedStyle(document.getElementById("cm-host")).opacity,
  }));
  ok(`(S5) 設定と文書が届いたら initial-render-ready を送り、本文のエリアが見える(${JSON.stringify(done)})`,
    done.sent && done.boot === null && done.opacity === "1", done);

  // (S6)
  await page.evaluate(() => {
    window.__reply({ type: "pandoc-detected", available: true });
    window.__reply({ type: "fonts-ready", installedFonts: ["A"], monospaceFonts: ["B"] });
  });
  await page.waitForTimeout(200);
  ok("(S6) pandoc-detected / fonts-ready を受けてもエラーにならない", errors.length === 0, errors);
  await page.close();
}

// ---- (S7) 先頭行が外部画像の文書を開いても、画像を2回作らない ----
// 本文のエリアを visibility:hidden で隠していたとき、先に画像が1回作られ、フォーカスで生の記法に戻り、
// また作り直されて、外部画像のリクエストが2回になった(.verify-extres.mjs の (D) がCIで落ちて発覚)。
{
  // 専用のページ(最小のモック)。installMockBridge は postMessage のたびに getComputedStyle を読むので、
  // スタイルとレイアウトの計算を強制し、描画の順序を変えてしまう(この検査が見たいものが消える)
  const page = await browser.newPage({ viewport: { width: 1100, height: 760 } });
  page.on("pageerror", (e) => errors.push(`s7: ${String(e.stack || e)}`));
  await page.addInitScript(() => {
    const l = []; window.__sent = [];
    window.chrome = { webview: { postMessage: (m) => window.__sent.push(m), addEventListener: (_t, f) => l.push(f) } };
    window.__reply = (d) => l.forEach((f) => f({ data: d }));
    window.__imgAdds = 0;
    new MutationObserver((ms) => { for (const m of ms) for (const n of m.addedNodes) {
      if (n.nodeType === 1 && (n.matches?.("img") || n.querySelector?.("img"))) window.__imgAdds++;
    } }).observe(document, { childList: true, subtree: true });
  });
  const requests = [];
  page.on("request", (r) => { if (!r.url().startsWith(`${BASE}/`)) requests.push(r.url()); });
  await page.route("https://blocked.example.test/**", (route) => route.fulfill({ status: 200, contentType: "image/png",
    body: Buffer.from("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=", "base64") }));
  await page.goto(`${BASE}/index.html`);
  await page.waitForSelector(".cm-content");
  await page.evaluate(() => window.__reply({ type: "apply-settings", loadRemoteResources: true }));
  await page.waitForTimeout(200);
  await page.evaluate(() => window.__reply({ type: "file-opened", fileName: "note.md", path: "C:\\work\\note.md",
    text: "![外部画像](https://blocked.example.test/on.png)\n\n(末尾)", encoding: "UTF-8", lineEnding: "CRLF", readOnly: false }));
  await page.waitForTimeout(500);
  const addsBeforeBlur = await page.evaluate(() => window.__imgAdds);
  ok(`(S7) 開いた直後(フォーカスで先頭行が生の記法のまま)は、画像の要素を作っていない(${addsBeforeBlur}回)`, addsBeforeBlur === 0);
  await page.evaluate(() => document.activeElement?.blur?.());
  await page.waitForTimeout(300);
  ok(`(S7) 先頭行が外部画像の文書を開いたとき、画像のリクエストは1回(${requests.length}回)`, requests.length === 1, requests);
  await page.close();
}

ok("ページのエラーが無い", errors.length === 0, errors);
await browser.close();
console.log(`\nNG=${ng}`);
process.exit(ng ? 1 : 0);
