// 更新の画面(仕様書 第4.1a節)。本体ウィンドウ(main.js)と設定ウィンドウ(settings-entry.js)の
// 両方で、ページごとに1回だけ取り付ける。文言と流れは Sash の ui/src/updates.ts に合わせてある。
//
//   帯のボタン … 起動時の確認で新しい版が見つかったとき(小窓は出さない)
//   通知       … 手動の確認の途中経過と結果。エラーは閉じるまで残す
//   小窓       … 「今すぐ更新」「あとで」「配布元を開く」
//   進行の小窓 … 入れ替えの準備中。Esc・×・背景では閉じない(Alt+F4 は C# 側が止める)
import { trapTabKey, focusModal } from "./focus-trap.js";

const BLOCKED = ["keydown", "keypress", "keyup", "beforeinput", "paste", "cut", "drop", "dragover", "contextmenu"];

export function installUpdateUI(bridge, { getEditRevision = () => 0 } = {}) {
  if (!bridge) return;
  let toast = null;
  let toastTimer = null;
  let banner = null;
  let ask = null;
  let progress = null;

  function element(tag, className, text) {
    const el = document.createElement(tag);
    if (className) el.className = className;
    if (text !== undefined) el.textContent = text;
    return el;
  }

  function button(label, primary, onClick) {
    const el = element("button", primary ? "pane-dialog-btn pane-dialog-btn-primary" : "pane-dialog-btn", label);
    el.type = "button";
    el.addEventListener("click", onClick);
    return el;
  }

  function closeToast() {
    clearTimeout(toastTimer);
    toast?.remove();
    toast = null;
  }

  function showNotice(kind, text) {
    closeToast();
    if (kind === "clear" || !text) return;
    toast = element("div", `update-toast${kind === "error" ? " error" : ""}`);
    toast.setAttribute("role", kind === "error" ? "alert" : "status");
    toast.append(element("span", "update-toast-text", text));
    if (kind !== "progress") {
      const close = element("button", "ad-banner-btn ad-banner-close", "閉じる");
      close.type = "button";
      close.addEventListener("click", closeToast);
      toast.append(close);
    }
    document.body.append(toast);
    if (kind === "info") toastTimer = setTimeout(closeToast, 8000);
  }

  // 画面の上の帯(メニューバー)に、控えめなボタンだけを出す。
  function showBanner(version) {
    const bar = document.getElementById("menubar");
    if (!bar) return;
    if (!banner) {
      banner = element("button", "update-banner-btn");
      banner.id = "btn-update";
      banner.type = "button";
      banner.addEventListener("click", () => bridge.postMessage({ type: "update-check" }));
      bar.prepend(banner);
    }
    banner.textContent = `新しい版 ${version} があります`;
  }

  function closeAsk() {
    ask?.destroy();
    ask = null;
  }

  function showAsk(msg) {
    closeAsk();
    if (progress) return;
    const overlay = element("div", "pane-dialog-overlay");
    const box = element("div", "pane-dialog-box update-dialog");
    box.setAttribute("role", "dialog");
    box.setAttribute("aria-modal", "true");
    box.setAttribute("aria-label", "新しい版があります");

    const head = element("div", "update-dialog-head");
    const close = element("button", "update-dialog-close");
    close.type = "button";
    close.title = "閉じる";
    close.setAttribute("aria-label", "閉じる");
    close.innerHTML = '<svg viewBox="0 0 24 24" width="16" height="16" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round"><path d="M6 6l12 12M18 6 6 18"/></svg>';
    close.addEventListener("click", closeAsk);
    head.append(element("div", "pane-dialog-title", "新しい版があります"), close);

    const lines = [`いまの版：${msg.current}　新しい版：${msg.latest}`];
    if (msg.notes) lines.push(msg.notes);
    lines.push(msg.canInstall
      ? "ダウンロードして照合（SHA256）してから入れ替え、Pane を再起動します。設定やデータはそのまま残ります。"
      : msg.reason);
    const body = element("div", "pane-dialog-message", lines.join("\n\n"));

    const actions = element("div", "pane-dialog-actions");
    const openPage = () => { closeAsk(); bridge.postMessage({ type: "update-open-page" }); };
    let first;
    if (msg.canInstall) {
      first = button("今すぐ更新", true, () => { closeAsk(); bridge.postMessage({ type: "update-install" }); });
      actions.append(first, button("あとで", false, closeAsk), button("配布元を開く", false, openPage));
    } else {
      first = button("配布元を開く", true, openPage);
      actions.append(first, button("あとで", false, closeAsk));
    }
    box.append(head, body, actions);
    overlay.append(box);

    const onKeydown = (e) => {
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        closeAsk();
        return;
      }
      // Enterはフォーカスのあるボタンに任せる。IMEの確定や本文へは届かせない
      if (e.key !== "Tab" && box.contains(e.target)) { e.stopPropagation(); return; }
      trapTabKey(e, box);
    };
    document.addEventListener("keydown", onKeydown, true);
    document.body.append(overlay);
    const restore = focusModal(first);
    ask = {
      destroy() {
        document.removeEventListener("keydown", onKeydown, true);
        overlay.remove();
        restore?.();
      },
    };
  }

  // 閉じる手段を持たない。キー入力・右クリックのメニュー・ドロップは受け止め、本文へも届かせない。
  function swallow(e) {
    e.preventDefault();
    e.stopImmediatePropagation();
  }

  function showProgress(open, percent) {
    if (!open) {
      if (!progress) return;
      for (const type of BLOCKED) {
        window.removeEventListener(type, swallow, true);
      }
      progress.overlay.remove();
      progress.restore?.();
      progress = null;
      return;
    }
    if (!progress) {
      closeAsk();
      closeToast();
      const overlay = element("div", "pane-dialog-overlay update-progress-overlay");
      const box = element("div", "pane-dialog-box");
      box.setAttribute("role", "dialog");
      box.setAttribute("aria-modal", "true");
      box.setAttribute("aria-label", "更新しています");
      box.tabIndex = -1;
      const bar = element("div", "settings-update-bar update-progress-bar");
      const fill = element("span");
      bar.append(fill);
      box.append(
        element("div", "pane-dialog-title", "更新しています"),
        element("div", "pane-dialog-message", "ダウンロードと照合をしています。終わると Pane が再起動します…"),
        bar);
      overlay.append(box);
      const restore = document.activeElement instanceof HTMLElement ? document.activeElement : null;
      restore?.blur();
      for (const type of BLOCKED) {
        window.addEventListener(type, swallow, true);
      }
      document.body.append(overlay);
      box.focus();
      progress = { overlay, fill, bar, restore: () => restore?.focus() };
    }
    // 割合が分からない間は、動き続ける表示にする
    progress.bar.classList.toggle("indeterminate", !(percent >= 0));
    progress.fill.style.width = percent >= 0 ? `${Math.min(100, percent)}%` : "";
  }

  bridge.addEventListener("message", (e) => {
    const msg = e && e.data;
    if (!msg) return;
    if (msg.type === "update-banner") showBanner(msg.version);
    else if (msg.type === "update-notice") showNotice(msg.kind, msg.text);
    else if (msg.type === "update-ask") showAsk(msg);
    else if (msg.type === "update-progress-modal") showProgress(msg.open, msg.percent);
    else if (msg.type === "request-edit-revision") {
      bridge.postMessage({ type: "edit-revision-response", requestId: msg.requestId, revision: getEditRevision() });
    }
  });
}
