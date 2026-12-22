---
name: Pane
description: 静かな仕事机のような、Windows 向けの Markdown・コードエディタ
colors:
  paper: "#FBFBFA"
  surface: "#FFFFFF"
  chrome-bg: "#EFF1F0"
  ink: "#1F2428"
  ink-sub: "#66707A"
  ink-mute: "#6B7378"
  chrome-fg: "#626A6E"
  rule: "#E4E7E6"
  line: "#DCE2E0"
  accent: "#2F6F68"
  accent-hover: "#0A5A56"
  accent-soft: "#E1EFED"
  code-bg: "#EEF1F3"
  input-bg: "#FAFBFB"
  danger: "#B03A2E"
  danger-soft: "#F9ECEA"
  on-accent: "#FFFFFF"
  paper-dark: "#14171A"
  surface-dark: "#1C2226"
  chrome-bg-dark: "#0E1012"
  ink-dark: "#E4E7E5"
  ink-sub-dark: "#93A0A8"
  ink-mute-dark: "#8A9296"
  rule-dark: "#242A2E"
  line-dark: "#2C343A"
  accent-dark: "#6FB3A8"
  accent-soft-dark: "#1E2C2B"
  code-bg-dark: "#0B0D0F"
  danger-dark: "#E07B6E"
typography:
  headline:
    fontFamily: "Inter, Noto Sans JP, system-ui, sans-serif"
    fontSize: "25.5px"
    fontWeight: 700
    lineHeight: 1.3
  title:
    fontFamily: "Inter, Noto Sans JP, system-ui, sans-serif"
    fontSize: "20.25px"
    fontWeight: 700
    lineHeight: 1.3
  body:
    fontFamily: "Inter, Noto Sans JP, system-ui, sans-serif"
    fontSize: "15px"
    fontWeight: 400
    lineHeight: 1.95
  ui:
    fontFamily: "Inter, Noto Sans JP, system-ui, sans-serif"
    fontSize: "12.5px"
    fontWeight: 400
  label:
    fontFamily: "Inter, Noto Sans JP, system-ui, sans-serif"
    fontSize: "11px"
    fontWeight: 400
  mono:
    fontFamily: "JetBrains Mono, BIZ UDゴシック, ui-monospace, monospace"
    fontSize: "12px"
    fontWeight: 400
rounded:
  xs: "4px"
  sm: "6px"
  md: "8px"
spacing:
  xxs: "4px"
  xs: "6px"
  sm: "8px"
  md: "10px"
  lg: "16px"
components:
  button:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.ink}"
    rounded: "{rounded.sm}"
    padding: "9px 16px"
  button-primary:
    backgroundColor: "{colors.accent}"
    textColor: "{colors.on-accent}"
    rounded: "{rounded.sm}"
    padding: "9px 16px"
  button-primary-hover:
    backgroundColor: "{colors.accent-hover}"
  button-danger:
    backgroundColor: "{colors.surface}"
    textColor: "{colors.danger}"
    rounded: "{rounded.sm}"
  button-danger-hover:
    backgroundColor: "{colors.danger-soft}"
  menu-item:
    textColor: "{colors.ink}"
    rounded: "{rounded.sm}"
    padding: "6px 10px"
  menu-item-hover:
    backgroundColor: "{colors.accent-soft}"
    textColor: "{colors.accent}"
  input:
    backgroundColor: "{colors.paper}"
    textColor: "{colors.ink}"
    rounded: "{rounded.sm}"
    padding: "4px 8px"
  panel:
    backgroundColor: "{colors.surface}"
    rounded: "{rounded.md}"
    padding: "4px"
  menubar:
    backgroundColor: "{colors.chrome-bg}"
    height: "28px"
    padding: "0 6px"
  statusbar:
    backgroundColor: "{colors.chrome-bg}"
    textColor: "{colors.chrome-fg}"
    height: "24px"
    padding: "0 10px"
---

# Design System: Pane

## Overview

**Creative North Star: 「静かな仕事机」**

机の上にあるのは紙(本文)だけで、道具は端に控えています。メニューバーとステータスバーは、本文より
わずかに沈んだ面と1本の罫線で区切るだけにして、書いている人の目が本文から離れないようにします。
必要な道具(メニュー、パレット、検索、ダイアログ)は、呼んだときだけ紙の上に一段浮かび、用が済めば消えます。

暗い見た目は後付けではなく、明るい見た目と同じ重みで設計します。テーマは9種類あり、ここに書いた値は
既定の明るいテーマと暗いテーマのものです。ほかの7テーマは、同じ役割の変数を `src/themes.css` で置き換えます。

**Key Characteristics:**

- 本文が主役。本文の領域には枠も角丸もありません。
- 面の明暗と1pxの罫線で区切ります。影は浮かぶものにだけ付けます。
- 色は控えめな無彩色と、深い青緑の1色です。
- アイコンと記号はすべて SVG(線幅1.75、16px)で、絵文字は使いません。

## Colors

わずかに緑を帯びた無彩色の紙と机に、深い青緑を1色だけ差します。

### Primary

- **深い青緑** (`accent`): 主ボタン、リンク、選択中の行やタブの文字、キーボード操作の枠など、
  「いまここ」と「押せる」を示す場所に使います。
- **青緑の薄い面** (`accent-soft`): ホバーと選択の面です。文字の色ではありません。

### Neutral

- **紙** (`paper`): 本文の地。
- **浮いた面** (`surface`): メニュー、パレット、ダイアログ、ボタンの地。
- **机** (`chrome-bg`): メニューバーとステータスバーの地。文字は `chrome-fg` を使います。
- **墨** (`ink`) と **薄墨** (`ink-sub`・`ink-mute`): 本文と補助の文字。
- **罫** (`rule`・`line`): `rule` は画面の区切り、`line` は部品の枠です。
- **朱** (`danger`・`danger-soft`): 失われる操作と、失敗の知らせだけに使います。

### Named Rules

**一色の決まり。** 強調に使う色は深い青緑だけです。仕様書の目安は「アクセントは1画面に1箇所まで」です。

**面と文字を分ける決まり。** 面の色(`accent-soft`)や地の色を、そのまま文字や枠に流用しません。
テーマによっては読めなくなります。明るいテーマで文字や枠に使うときは、濃い方の `--accent-ink` を使います。

## Typography

**本文と UI:** Inter、和文は Noto Sans JP。
**等幅:** JetBrains Mono、和文は BIZ UDゴシック。

本文と画面の道具は同じ書体です。見出しも同じ書体で、大きさと太さだけで差を付けます。
フォントは同梱せず、PC に入っているものを使います。利用者は設定で本文と等幅のフォントを変えられます。

### Hierarchy

- **見出し1** (700, 25.5px, 行送り1.3): 本文の大見出し。大きさは本文の文字サイズに比例します。
- **見出し2** (700, 20.25px, 行送り1.3): 本文の中見出し。
- **本文** (400, 15px, 行送り1.95): 日本語のために広めの行送りにします。
- **UI** (400, 12.5px): メニュー、一覧、設定の項目。
- **ラベル** (400, 11px): ステータスバー、補足。
- **等幅** (400, 12px、ショートカット表示は10.5〜11px): コードとキーの表示。

仕様書 10.3 は「太さは400と500のみ」としていますが、本文の見出しは700で描かれています。

## Layout

ウィンドウは上から、タイトルバー、メニューバー(28px)、本文、ステータスバー(24px)の四段です。
サイドバー(幅240px)は必要なときだけ左に出します。本文の最大幅の既定は、本文の文字の42字ぶんです。
左右の余白の既定は12pxで、どちらも設定で変えられます。

部品の中の余白は 4・6・8・10px、まとまりの間は 16px が基本です。窓は 640×480 まで縮めても、
操作が窓の外へ出ないようにします(入らない列は折り返します)。

## Elevation & Depth

奥行きは二段だけです。紙と机は同じ高さで、面の明暗と罫線で分けます。呼ばれて現れるもの
(メニュー、右クリックメニュー、コマンドパレット、検索、ダイアログ、帯のお知らせ)は一段浮き、影が付きます。

### Shadow Vocabulary

- **浮き** (`box-shadow: 0 6px 24px rgba(16,24,32,.14)`、暗いテーマは `rgba(0,0,0,.5)`): 浮かぶパネル全般。

### Named Rules

**浮くものだけの決まり。** 影は浮かぶパネルにだけ付けます。常に画面にある部品には付けません。
仕様書 10.1 は「影を使わない」と書いていますが、浮かぶものを例外とするのが実際の決まりです。

## Shapes

角は控えめです。操作する部品(ボタン、入力欄、一覧の行)は6px、浮かぶパネルは8px、
小さな印(チップ、コード片)は4px以下です。本文の領域に角丸はありません。
グラデーションと光彩は使いません。

## Components

### Buttons

控えめな、枠つきの小さな面です。地は浮いた面、枠は `line`、角丸6px、余白 9px 16px、14px・太さ500。
主ボタンは深い青緑の塗りに白文字で、ホバーで濃くします。失う操作は朱の文字で、ホバーで薄い朱の面にします。
小さいボタン(`.btn.tiny`)は余白 5px 10px、12px で、角丸は8pxです(ほかの部品の6pxと揃っていません)。

### Menus and Palette

浮いた面に、角丸8pxの枠と影。行は12.5px、余白 6px 10px、角丸6px。ホバーと選択は青緑の薄い面に
青緑の文字です。使えない項目は薄くし、理由を横に出します。ショートカットは等幅の小さな文字で右に置きます。

### Inputs

地は紙の色、枠は `line`、角丸6px。フォーカスで2pxの青緑の枠を付けます。

### Menubar and Status Bar

机の色の帯に、本文と区切る罫線を1本。メニューバーは28px、ステータスバーは24px・11pxです。
メニューバー右端のアイコンは、オンの状態を青緑の薄い面で示します。

### 記法の表示と隠し

この製品の特徴です。Markdown の記号は、カーソルがその行に来たときだけ現れます。切り替えは
120msのフェードで、ここだけに手をかけ、ほかは静かに保ちます。

### Motion

記法の表示は120ms、パネルとタブの切り替えは160msです。`prefers-reduced-motion` の指定があれば、
すべて止めます。

## Do's and Don'ts

### Do:

- **Do** 本文として読む文字は、9テーマすべてでコントラスト比4.5以上にする。枠と目印は3以上。
- **Do** 色と書体は CSS 変数から取り、テーマを変えても壊れないようにする。
- **Do** アイコンは SVG(線幅1.75、16px)で描く。
- **Do** 浮かぶパネルには、決まった1種類の影(`--shadow-pop`)だけを使う。

### Don't:

- **Don't** 絵文字や、文字で描いた記号をアイコンにしない。
- **Don't** グラデーションや光彩を使わない。
- **Don't** 本文の領域を枠やカードで囲まない。
- **Don't** 仕様書に無い色や書体を、新しく持ち込まない。
