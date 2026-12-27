namespace Pane;

/// <summary>
/// 更新の入れ替えの前後で何をするかの判断(仕様書 第4.1a節)。
///
/// ・入れ替えて再起動したあと、更新の直前に開いていた資料を開き直す(U-04b)。
///   以前は再起動すると空のウィンドウで立ち上がり、開いていたファイルを開き直す手間がかかった
///   (起動時の動作を「前回のセッションを復元」にしている人だけは戻っていたが、それは
///   最後に全部閉じたときの一覧で、更新の直前の一覧ではない)。
/// ・引数は、配った版の間の約束なので変えない(--after-update は v1.6.1 までの更新処理が付ける)。
///
/// 通信・ファイル・時刻・プロセスに触れない判定だけをここへ切り出し、Pane.Tests側で固定する。
/// </summary>
internal static class UpdateRestartLogic
{
    /// <summary>更新で入れ替わった新しい側として起動されたことを示す引数。次に古い側のPIDが続く。</summary>
    internal const string AfterUpdateArg = "--after-update";

    /// <summary>ウィンドウを出さずに常駐で待つ(B-1)。</summary>
    internal const string PreloadArg = "--preload";

    /// <summary>
    /// 常駐はするが、起動時のウィンドウは普通に開く。常駐していたPaneを、開いていた資料ごと
    /// 入れ替えるときに使う。<see cref="PreloadArg"/>のままだと最初のウィンドウ要求まで何も開かず、
    /// 常駐を外して起動すると、最後のウィンドウを閉じたときに常駐が終わってしまう
    /// (ログオン時の起動からの常駐が、更新を境に途切れていた)。
    /// </summary>
    internal const string StayResidentArg = "--stay-resident";

    /// <summary>
    /// 再起動のあとに開き直すファイルの一覧。開いていたもの、更新の途中で開くよう頼まれたもの、の順。
    /// 空や重複(大文字小文字の違いだけのものを含む)は除く。
    /// </summary>
    internal static List<string> CollectReopenPaths(IEnumerable<string?> openPaths, IEnumerable<string?> requestedDuringUpdate)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? path in openPaths.Concat(requestedDuringUpdate))
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (seen.Add(path)) result.Add(path);
        }
        return result;
    }

    /// <summary>
    /// 起動時に、更新の前に控えた一覧から開くものを決める。
    /// 控えが無ければnull(通常の起動手順に任せる)。控えがあれば、まだ存在するものだけを返す。
    /// 空の一覧が返ったときは、通常の起動手順(前回のセッションの復元など)には進まず、
    /// 空の文書を1枚開く。更新の直前に開いていなかったものを持ち出さないため。
    /// </summary>
    internal static List<string>? DecideReopenOnStartup(IReadOnlyList<string>? record, Func<string, bool> fileExists)
    {
        if (record is null) return null;
        return record.Where(p => !string.IsNullOrWhiteSpace(p) && fileExists(p)).ToList();
    }
}
