# Pane

Windows 向けの Markdown エディタです。インストール不要の単一実行ファイルで動きます。

Markdown をそのまま書きながら整形結果が見える（ライブプレビュー）エディタでありながら、
`.js` `.py` `.cs` `.json` などのコードファイルを開くと、**行番号付き・シンタックスハイライト付きの
コードエディタとしても使えます**。日々のメモ帳としても、ソースやログを覗く道具としても、
この1本で済ませられます。

![Markdown を書きながら整形結果が見える画面](docs/images/01-markdown.png)

見出し・表・Callouts・数式が、書いたそばから整形されて見えます。記号は消えず、
カーソルがその行に来たときだけ元の記法が現れます。

| 暗いテーマ | コードファイルを開いたところ |
| --- | --- |
| ![暗いテーマ](docs/images/02-markdown-dark.png) | ![コードモード](docs/images/03-code.png) |

## 主な特徴

- **インストール不要** — `Pane.exe` を好きな場所に置くだけ。レジストリを勝手に書き換えません
- **自分から外部へ問い合わせに行くのは更新の確認だけ** — 使用状況の送信も、テーマのダウンロードも、画像アップロード連携もありません。書いた内容が外部へ送信されることはありません（文書中の`https://`の画像や埋め込みは既定では読み込まず、プレースホルダを表示します。読み込むと参照先に「開かれたこと」が伝わるためです。詳細は取扱説明書「外部通信について」）
- **Markdown を書いたまま整形して見せる** — 見出し・表・数式・Mermaid図・脚注・Callouts に対応
- **約60種類の言語のシンタックスハイライト** — 折りたたみ、インデントガイド、カラープレビュー付き
- **文字コードと改行コードを保って開き直す** — Shift_JIS の古いテキストもそのまま扱えます
- **9種類のテーマ** — カスタム CSS も読み込めます。見本を見ながら色や書体を選んで作る画面もあります
- **PDF / HTML / Word / EPUB などへのエクスポート**（一部は Pandoc が必要）

## 動作環境

- Windows 10 / 11（64ビット）
- WebView2 ランタイム（Windows 11 には標準で入っています）

## インストール

[Releases](../../releases) から Zip をダウンロードして展開し、`インストール.cmd` を実行してください（入れる先を尋ねます）。
`Pane.exe` を直接実行しても使えますが、その場合はアプリからの入れ替えが使えません。

`Pane.exe` と `dist` フォルダは同じ場所に置いたままにしてください。

設定・カスタムCSS・自動保存・ログは、`Pane.exe` の隣の `data` フォルダに作られます。
PCを引っ越すときは、展開したフォルダごと運べば設定もそのまま使えます。
`Program Files` など書き込めない場所に置いたときだけ、`%LOCALAPPDATA%\Pane\` に作られます。
アンインストールは `アンインストール.cmd`（`data` フォルダは残ります）か、フォルダごとの削除です。

## 使い方

起動後に **F1キー** を押すと取扱説明書が開きます。

## 更新

起動時に配布元（GitHub の [Releases](../../releases)）へ接続して、新しい版があるかを調べます。
**この接続は、設定 → バージョン情報 → 「起動時に確認」で切れます。** 見つかっても画面の上に
「新しい版 x.y.z があります」と出すだけで、勝手には入れ替えません。「今すぐ確認」でも調べられます。

「今すぐ更新」を押すと、ZIP をダウンロードして SHA256 を照合し、入れ替えて再起動します。
設定やデータ、自分で足したファイルは残り、開いていたファイルは開き直します。
（照合値も ZIP と同じ場所から取るため、転送中の破損は検出できますが、配布元が乗っ取られた場合までは防げません。）

自分で入れ替えられるのは、`インストール.cmd` で入れたフォルダ（`installed-files.txt` があるもの）だけです。

**v1.6.1 以前から上げた場合は、一度だけ手で入れ直してください。** ZIP を展開して `インストール.cmd` を実行し、
いま使っている Pane のフォルダを指定します（Pane は終了しておきます）。次の版からは自動で入れ替えられます。

### 社内で配る

確認先には、GitHub のほかに `https` の `latest.json` か共有フォルダ（完全なパス）を指定できます。
リリースの ZIP と `latest.json` を同じ場所に置いてください。
`Pane.exe` の横に `Pane.update.json` を置くと、利用者の設定より優先します。

```json
{ "source": "\\\\server\\share\\Pane", "checkOnStartup": true, "disabled": false }
```

Pane が外部へ送るのは確認とダウンロードの要求だけで、文書や使用状況は含みません。

## ビルド

```bash
npm install
npm run build                      # dist/ を生成（Pane/FileTypes.generated.cs もここで作られます）
dotnet publish Pane/Pane.csproj -c Release -r win-x64 --self-contained true -o publish
```

`npm run build` を先に実行する必要があります（C# 側がその生成物に依存しているため）。

```bash
npm run verify         # 回帰スイート（77本・約3300件）を全数実行する
dotnet test            # C# 側のテスト
npm run screenshots    # この README の画面写真を撮り直す（docs/images/）
```

## リリース

1. `Pane/Pane.csproj` の `<Version>` を上げてコミットする（バージョンの正本はここだけ）
2. 同じ版のタグを付けて push する

```bash
git tag v1.2.3 && git push origin v1.2.3   # 実際の版に読み替える
```

GitHub Actions が Zip を組み立て、SHA256 を添えた**下書きの**リリースを作ります
（[.github/workflows/release.yml](.github/workflows/release.yml)）。
変更点を書き足して公開してください。公開は自動では行いません。

手元で Zip を作りたい場合（Windows）:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\release.ps1
```

## 構成

C# (WinForms) が窓とファイル I/O を担い、その中の WebView2 で動く CodeMirror 6 が本文を扱う、
という二層構成です。両者は postMessage でやり取りします。

| | |
|---|---|
| `Pane/` | C# 側。ウィンドウ、ファイル I/O、設定、関連付け、エクスポート |
| `src/` | JS 側。エディタ本体、メニュー、サイドバー、設定画面 |
| `docs/` | 仕様書と取扱説明書 |
| `scripts/` | ビルドとリリースのスクリプト |

## ライセンス

MIT License（[LICENSE](LICENSE) を参照）

同梱している主なオープンソースソフトウェア:

| ライブラリ | ライセンス |
|---|---|
| [CodeMirror 6](https://codemirror.net/) | MIT |
| [Lezer](https://lezer.codemirror.net/) | MIT |
| [Mermaid](https://mermaid.js.org/) | MIT |
| [MathJax](https://www.mathjax.org/) | Apache-2.0 |

アプリ内では 設定 → バージョン情報 からも確認できます。
