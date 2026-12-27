namespace Pane.Tests;

/// <summary>
/// 更新の入れ替えの前後の判断(<see cref="UpdateRestartLogic"/>。仕様書 第4.1a節)を固定するテスト。
///
/// ・更新で再起動すると、以前は空のウィンドウで立ち上がり、開いていた資料を開き直す手間がかかった。
/// ・常駐していたPaneを更新すると、新しい側が常駐を引き継がず、最後のウィンドウを閉じたときに
///   終わってしまっていた(ログオン時の起動からの常駐が、更新を境に途切れる)。
/// ・自動の入れ替えは、作業中のウィンドウを閉じないことが約束。本体のウィンドウや
///   設定などの補助ウィンドウが見えている間は入れ替えない。
/// </summary>
public class UpdateRestartLogicTests
{
    // ---- 開き直すファイル ----

    [Fact]
    public void 開いていたものと更新中に頼まれたものをこの順で集める()
    {
        List<string> paths = UpdateRestartLogic.CollectReopenPaths(
            new[] { @"C:\a.md", @"C:\b.md" }, new[] { @"C:\c.md" });
        Assert.Equal(new[] { @"C:\a.md", @"C:\b.md", @"C:\c.md" }, paths);
    }

    [Fact]
    public void 無題の文書と重複は除く()
    {
        // 無題(パス無し)の文書は開き直せない。大文字小文字だけ違うパスはWindowsでは同じファイル。
        List<string> paths = UpdateRestartLogic.CollectReopenPaths(
            new string?[] { @"C:\a.md", null, "", @"c:\A.MD" }, new string?[] { null, @"C:\a.md" });
        Assert.Equal(new[] { @"C:\a.md" }, paths);
    }

    [Fact]
    public void 控えが無ければ通常の起動に任せる()
    {
        Assert.Null(UpdateRestartLogic.DecideReopenOnStartup(null, _ => true));
    }

    [Fact]
    public void 控えのうち消えたファイルは開かない()
    {
        List<string>? paths = UpdateRestartLogic.DecideReopenOnStartup(
            new[] { @"C:\a.md", @"C:\消した.md" }, p => p == @"C:\a.md");
        Assert.Equal(new[] { @"C:\a.md" }, paths);
    }

    [Fact]
    public void 控えが空でも控えありとして扱う()
    {
        // 無題の文書だけを開いていた。前回のセッションの復元に進むと、更新の直前に開いていなかった
        // ファイルが出てくるので、空の一覧(=空の文書を1枚)として返す。
        List<string>? paths = UpdateRestartLogic.DecideReopenOnStartup(Array.Empty<string>(), _ => true);
        Assert.NotNull(paths);
        Assert.Empty(paths!);
    }
}

