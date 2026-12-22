// 全画面の講評(2026-12)で直した不具合の回帰確認。ポートは8204。
//   F1: 確認画面の「キャンセル」にフォーカスがあるときEnterで実行されない
//   F2: 検索語が無いF3・すべて置換で、CodeMirror標準の英語パネルが出ない
//   F4: 閉じたサイドバーの中へTabで移れない
//   F21: すべて置換の件数が出る
import pw from "playwright";
const { chromium } = pw;

const BASE = "http://localhost:8204/index.html";
const browser = await chromium.launch();
let okCount = 0, ngCount = 0;
const ok = (label, cond) => { console.log(`${cond ? "OK  " : "NG  "} ${label}`); if (cond) okCount++; else ngCount++; };
const errors = [];

const page = await browser.newPage();
page.on("pageerror", (e) => errors.push(String(e.stack || e)));
await page.goto(BASE, { waitUntil: "load" });
await page.waitForSelector(".cm-content", { timeout: 15000 });
await page.waitForTimeout(300);

ok("閉じたサイドバーはinert", await page.evaluate(() => document.getElementById("sidebar").inert));

await page.evaluate(() => window.__paneDebugEditor.setValue("りんご\nりんご\nみかん\n"));
await page.click(".cm-content");
await page.keyboard.press("F3");
await page.waitForTimeout(200);
ok("検索語が無いF3で標準パネルが出ない", (await page.locator(".cm-panel.cm-search").count()) === 0);
ok("検索語が無いF3で自前の検索パネルが開く", await page.locator("#search-query, .search-row input").first().isVisible());

await page.click("#replace-all", { force: true }).catch(() => {});
await page.waitForTimeout(100);
ok("置換欄が閉じていても標準パネルは出ない", (await page.locator(".cm-panel.cm-search").count()) === 0);
await page.keyboard.press("Escape");
await page.keyboard.press("Control+h");
await page.locator(".search-row input[type=text]").first().fill("りんご");
await page.locator(".search-row input[type=text]").nth(1).fill("ぶどう");
await page.click("#replace-all");
await page.waitForTimeout(400);
ok("すべて置換の件数が出る", (await page.locator("body").innerText()).includes("2件を置換しました"));
await page.keyboard.press("Escape");

// F1: 最後の文書を失う確認を出して、Enter(フォーカスはキャンセル)で実行されないこと
await page.evaluate(() => window.__paneDebugEditor.setValue("未保存の内容\n"));
await page.click(".cm-content");
await page.keyboard.type("x");
await page.keyboard.press("Control+n");
await page.waitForTimeout(300);
ok("確認画面が出る", (await page.locator(".pane-dialog-actions").count()) === 1);
ok("フォーカスはキャンセル", await page.evaluate(() => document.activeElement?.textContent === "キャンセル"));
await page.keyboard.press("Enter");
await page.waitForTimeout(300);
ok("Enterで確認画面が閉じる", (await page.locator(".pane-dialog-actions").count()) === 0);
ok("内容は残る", await page.evaluate(() => document.querySelector(".cm-content").textContent.includes("未保存の内容")));

// ---- 案を確認して入れた改善 ----
await page.reload();
await page.waitForSelector(".cm-content");
ok("サイドバー切替はステータスバーだけ", await page.evaluate(() => !document.getElementById("btn-menu-sidebar") && !!document.getElementById("status-sidebar")));
await page.keyboard.press("F9");
ok("タイプライターモードがステータスバーに出る", await page.locator("#status-typewriter").isVisible());
await page.keyboard.press("F9");
ok("切ると消える", !(await page.locator("#status-typewriter").isVisible()));

await page.keyboard.press("Control+,");
await page.waitForSelector(".settings-nav-item");
const save = page.locator('[data-act="save"]');
ok("変更が無い間は保存を押せない", await save.isDisabled());
await page.locator(".settings-nav-item", { hasText: "キーボード" }).click();
await page.locator(".kb-filter").fill("太字");
ok("キー設定を名前で絞り込める", (await page.locator(".settings-content .kb-group").count()) === 1);

ok("ページエラーが無い", errors.length === 0);
if (errors.length) console.log(errors);
await browser.close();
console.log(`OK=${okCount} NG=${ngCount}`);
process.exit(ngCount ? 1 : 0);
