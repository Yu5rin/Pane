// 更新の画面(仕様書 第4.1a節)の検証。ポートは8214。
//
// 確認するのは、C#からのメッセージで帯・通知・小窓が仕様どおりに出ること、利用者の操作で
// 正しいメッセージを送ること。実際の通信・ダウンロード・入れ替えはC#側の担当で、
// Pane.Tests/UpdateTests.cs が確かめる。
//
//   (A) 設定画面の「更新」欄
//   (B) 「新しい版があります」の小窓
//   (C) 更新中の小窓は閉じられない
//   (D) 通知
//   (E) 本体ウィンドウの帯と、本文が変わった回数の返答
const PORT = 8214;
import pw from "playwright";
const { chromium } = pw;
const browser = await chromium.launch();

let okCount = 0, ngCount = 0;
const ok = (label, cond) => { console.log(`${cond ? "OK  " : "NG  "} ${label}`); if (cond) okCount++; else ngCount++; };

const allErrors = [];
const allConsoleErrors = [];

const SETTINGS_REPLY = {
  type: "settings",
  theme: "light",
  appVersion: "1.6.1",
  licenses: [{ name: "CodeMirror 6", license: "MIT License" }],
  updateSource: "",
  updateManagedSource: false,
  updateManagedCheck: false,
  updateDisabledReason: "",
  checkUpdateOnStartup: true,
};

async function newPage(file) {
  const page = await browser.newPage();
  page.on("pageerror", (e) => allErrors.push(String(e.stack || e)));
  page.on("console", (m) => { if (m.type() === "error") allConsoleErrors.push(m.text()); });
  await page.addInitScript(() => {
    const listeners = [];
    window.__sent = [];
    window.chrome = {
      webview: {
        postMessage: (m) => { window.__sent.push(m); },
        addEventListener: (_t, fn) => listeners.push(fn),
      },
    };
    window.__reply = (data) => listeners.forEach((fn) => fn({ data }));
  });
  await page.goto(`http://localhost:${PORT}/${file}`);
  await page.waitForTimeout(700);
  return page;
}

async function settingsPage(extra = {}) {
  const page = await newPage("settings-window.html");
  await reply(page, { ...SETTINGS_REPLY, ...extra });
  const cats = await page.$$eval(".settings-nav-item", (els) => els.map((e) => e.textContent.trim()));
  await page.click(`.settings-nav-item >> nth=${cats.indexOf("バージョン情報")}`);
  await page.waitForTimeout(200);
  return page;
}

async function reply(page, data) {
  await page.evaluate((d) => window.__reply(d), data);
  await page.waitForTimeout(150);
}

const sent = (page, type) => page.evaluate((t) => window.__sent.filter((m) => m.type === t), type);
const sectionText = (page) => page.$eval("[data-update-section]", (el) => el.textContent);
const dialogButtons = (page) =>
  page.$$eval(".update-dialog .pane-dialog-actions button", (els) =>
    els.map((b) => `${b.textContent}${b.classList.contains("pane-dialog-btn-primary") ? "*" : ""}`));

// ============================================================
// (A) 設定の「更新」欄
// ============================================================
{
  const page = await settingsPage();
  const text = await sectionText(page);
  ok("(A) いまの版を出す", text.includes("いまの版：1.6.1"));
  ok("(A) 起動時に確認の説明を出す", text.includes("見つかったときは知らせるだけで、勝手には入れ替えません"));
  ok("(A) 開いただけでは確認しない", (await sent(page, "update-check")).length === 0);
  ok("(A) 自動で入れる設定は無い", (await page.$('[data-field="autoUpdate"]')) === null);

  await page.click('[data-update-action="check"]');
  ok("(A) 「今すぐ確認」でupdate-checkを送る", (await sent(page, "update-check")).length === 1);
  await page.click('[data-update-action="logs"]');
  ok("(A) 「ログのフォルダを開く」でopen-log-folderを送る", (await sent(page, "open-log-folder")).length === 1);

  await page.fill("[data-update-source]", "http://example.com/");
  await page.press("[data-update-source]", "Tab");
  const saved = await sent(page, "update-save-source");
  ok("(A) 確認先は欄を離れたときに送る", saved.length === 1 && saved[0].value === "http://example.com/");
  await reply(page, { type: "update-source-result", ok: false, error: "http は使えません。", value: "" });
  ok("(A) 入力の誤りはその場に出す",
    await page.$eval("[data-update-source-error]", (el) => !el.hidden && el.textContent === "http は使えません。"));
  await reply(page, { type: "update-source-result", ok: true, error: "", value: "" });
  ok("(A) 直れば誤りを消す", await page.$eval("[data-update-source-error]", (el) => el.hidden));
  await page.close();
}
{
  const page = await settingsPage({ updateManagedSource: true, updateManagedCheck: true, updateSource: "\\\\fs\\Pane" });
  ok("(A) 管理者の設定があることを出す", (await sectionText(page)).includes("Pane.update.json"));
  ok("(A) 管理者の確認先は変えられない", await page.$eval("[data-update-source]", (el) => el.disabled));
  ok("(A) 管理者の「起動時に確認」は変えられない",
    await page.$eval('[data-field="checkUpdateOnStartup"]', (el) => el.disabled));
  await page.close();
}
{
  const page = await settingsPage({ updateDisabledReason: "管理者の設定で、更新は止められています。" });
  ok("(A) 止められている理由を出す", (await sectionText(page)).includes("更新は止められています"));
  ok("(A) 止められていれば確認できない", await page.$eval('[data-update-action="check"]', (el) => el.disabled));
  await page.close();
}

// ============================================================
// (B) 「新しい版があります」の小窓
// ============================================================
{
  const page = await settingsPage();
  const ask = { type: "update-ask", current: "1.6.1", latest: "1.7.0", notes: "不具合を直しました", canInstall: true, reason: "" };
  await reply(page, ask);
  ok("(B) 見出し", (await page.textContent(".update-dialog .pane-dialog-title")) === "新しい版があります");
  const body = await page.textContent(".update-dialog .pane-dialog-message");
  ok("(B) 本文の順(版・更新内容・説明)",
    body.indexOf("いまの版：1.6.1　新しい版：1.7.0") === 0
    && body.indexOf("不具合を直しました") > 0
    && body.indexOf("ダウンロードして照合（SHA256）してから入れ替え、Pane を再起動します。設定やデータはそのまま残ります。")
      > body.indexOf("不具合を直しました"));
  ok(`(B) ボタンの並び ${JSON.stringify(await dialogButtons(page))}`,
    JSON.stringify(await dialogButtons(page)) === JSON.stringify(["今すぐ更新*", "あとで", "配布元を開く"]));

  await page.keyboard.press("Escape");
  await page.waitForTimeout(100);
  ok("(B) Escは「あとで」", (await page.$(".update-dialog")) === null && (await sent(page, "update-install")).length === 0);
  await reply(page, ask);
  await page.click(".update-dialog-close");
  ok("(B) ×は「あとで」", (await page.$(".update-dialog")) === null && (await sent(page, "update-install")).length === 0);
  await reply(page, ask);
  await page.keyboard.press("Enter");
  await page.waitForTimeout(100);
  ok("(B) 主ボタンでupdate-installを送る", (await sent(page, "update-install")).length === 1);

  await reply(page, { ...ask, canInstall: false, reason: "この場所には書き込めないため、入れ替えできません。", notes: "" });
  ok("(B) 入れ替えられなければ理由を出す",
    (await page.textContent(".update-dialog .pane-dialog-message")).includes("書き込めない"));
  ok(`(B) 入れ替えられないときの並び ${JSON.stringify(await dialogButtons(page))}`,
    JSON.stringify(await dialogButtons(page)) === JSON.stringify(["配布元を開く*", "あとで"]));
  await page.click(".update-dialog .pane-dialog-btn-primary");
  ok("(B) 「配布元を開く」でupdate-open-pageを送る", (await sent(page, "update-open-page")).length === 1);

  // ============================================================
  // (C) 更新中の小窓は閉じられない
  // ============================================================
  await reply(page, { type: "update-progress-modal", open: true, percent: -1 });
  const progressText = await page.textContent(".update-progress-overlay");
  ok("(C) 見出しと本文", progressText.includes("更新しています")
    && progressText.includes("ダウンロードと照合をしています。終わると Pane が再起動します…"));
  ok("(C) 閉じるボタンは無い", (await page.$(".update-progress-overlay button")) === null);
  await page.keyboard.press("Escape");
  await page.mouse.click(5, 5);
  await page.waitForTimeout(100);
  ok("(C) Escと背景のクリックでは閉じない", (await page.$(".update-progress-overlay")) !== null);
  await reply(page, { type: "update-progress-modal", open: true, percent: 40 });
  ok("(C) 進行を表示する", (await page.$eval(".update-progress-bar span", (el) => el.style.width)) === "40%");
  await reply(page, { type: "update-progress-modal", open: false });
  ok("(C) C#の指示で閉じる", (await page.$(".update-progress-overlay")) === null);

  // ============================================================
  // (D) 通知
  // ============================================================
  await reply(page, { type: "update-notice", kind: "progress", text: "更新を確認しています…" });
  ok("(D) 途中経過を出す", (await page.textContent(".update-toast")) === "更新を確認しています…");
  await reply(page, { type: "update-notice", kind: "error", text: "更新できませんでした：接続できません" });
  ok("(D) エラーは閉じる操作つきで残る", (await page.$$(".update-toast")).length === 1
    && (await page.$(".update-toast.error button")) !== null);
  await page.click(".update-toast button");
  ok("(D) 閉じられる", (await page.$(".update-toast")) === null);
  await reply(page, { type: "update-notice", kind: "info", text: "最新の版です（1.6.1）" });
  await reply(page, { type: "update-notice", kind: "clear", text: "" });
  ok("(D) clearで消える", (await page.$(".update-toast")) === null);
  await page.close();
}

// ============================================================
// (E) 本体ウィンドウ
// ============================================================
{
  const page = await newPage("index.html");
  ok("(E) 既定では帯にボタンが無い", (await page.$("#btn-update")) === null);
  await reply(page, { type: "update-banner", version: "1.7.0" });
  ok("(E) 上の帯に控えめなボタンを出す",
    (await page.textContent("#menubar #btn-update")) === "新しい版 1.7.0 があります");
  ok("(E) 小窓は出さない", (await page.$(".update-dialog")) === null);
  await page.click("#btn-update");
  ok("(E) 押すとupdate-checkを送る", (await sent(page, "update-check")).length === 1);

  const revision = async (id) => {
    await reply(page, { type: "request-edit-revision", requestId: id });
    const all = await sent(page, "edit-revision-response");
    return all.find((m) => m.requestId === id)?.revision;
  };
  const before = await revision(1);
  await page.click(".cm-content");
  await page.keyboard.type("a");
  await page.waitForTimeout(150);
  const after = await revision(2);
  ok(`(E) 本文が変わると回数が増える ${before} -> ${after}`, Number.isInteger(before) && after > before);

  const length = () => page.$eval(".cm-content", (el) => el.textContent);
  const textBefore = await length();
  await reply(page, { type: "update-progress-modal", open: true, percent: -1 });
  await page.keyboard.type("zzz");
  await page.waitForTimeout(150);
  ok("(E) 更新中はキー入力が本文へ届かない", (await length()) === textBefore);
  await page.close();
}

ok(`ページエラー0件 ${JSON.stringify(allErrors)}`, allErrors.length === 0);
ok(`コンソールエラー0件 ${JSON.stringify(allConsoleErrors)}`, allConsoleErrors.length === 0);

console.log(`--- 集計: OK=${okCount} NG=${ngCount}`);
await browser.close();
process.exit(ngCount > 0 ? 1 : 0);
