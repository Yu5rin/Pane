namespace Pane;

/// <summary>
/// 起動済みのPaneと、あとから起動したPaneがパイプで交わす「依頼」の種類を見分ける
/// (<see cref="SingleInstance"/> と <see cref="SingleInstanceServer"/> の取り決め)。
///
/// 【なぜ要るか】(2026-12 の点検、ログオン時の起動でアイコンが出ない件)
/// ログオン時の自動起動(--preload)が、先に手動で起動されたPaneに負けたとき、以前は何も送らずに
/// 終了していた。先に起動した側は「手動の起動」なので常駐しない設定で、ウィンドウを閉じると
/// Paneごと(通知領域のアイコンも)終わる。利用者が「PCの起動時から常駐する」をオンにしている以上、
/// 負けた側は「常駐にしてほしい」と先にいる側へ頼んで終わるべきだった。
///
/// 依頼の行は、ファイルパスとして解釈されない形にする(Windowsのパスには制御文字を使えない)。
/// 古い版のPaneが先にいて、この行を受け取っても、存在しないパスを開こうとするだけで済む。
/// 外の世界に触れない判断だけをここに置き、Pane.Tests で固定する。
/// </summary>
internal static class SingleInstanceProtocol
{
    /// <summary>「最後のウィンドウを閉じても常駐してほしい」という依頼の行。</summary>
    public const string ResidentRequestLine = "\u001bPANE:RESIDENT";

    public static bool IsResidentRequest(string? line) =>
        string.Equals(line, ResidentRequestLine, StringComparison.Ordinal);
}
