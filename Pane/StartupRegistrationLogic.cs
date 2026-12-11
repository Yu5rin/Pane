namespace Pane;

/// <summary>スタートアップ(ログオン時の自動起動)の登録が、今どういう状態か。</summary>
internal enum StartupRegistrationState
{
    /// <summary>登録が無い。</summary>
    NotRegistered,

    /// <summary>この exe を --preload で起動する登録があり、Windows 側でも無効にされていない(正常)。</summary>
    Registered,

    /// <summary>登録は有るが、別の場所の exe を指している(フォルダを移した・別の場所のPaneで設定した)。</summary>
    OtherLocation,

    /// <summary>登録は有るが、--preload が付いていない(常駐の起動にならない)。</summary>
    MissingPreloadArgument,

    /// <summary>登録は有るが、Windows 側(タスクマネージャーや設定の「スタートアップ」)で無効にされている。</summary>
    DisabledByWindows,
}

/// <summary>
/// スタートアップ登録の状態の判定と、利用者・ログへ出す文面。
///
/// 【なぜ要るか】(2026-12 の点検、ログオン時の起動でアイコンが出ない件)
/// 設定「PCの起動時からあらかじめ常駐しておく」はオンのまま、登録が無い・別の場所を指している・
/// Windows 側で無効にされている、のいずれかだと、Pane はログオン時に起動しない。それを検出も
/// 表示もしていなかったので、利用者は「起動しているのか」を知る手立てが無かった。
/// 登録は設定を切り替えた瞬間にしか行わず(StartupService)、Pane のフォルダを移すと食い違う。
///
/// レジストリを読む処理は StartupService に置き、ここには外の世界に触れない判断だけを置く
/// (Pane.Tests へソースごと取り込む)。
/// </summary>
internal static class StartupRegistrationLogic
{
    /// <summary>Run キーの値(例: <c>"C:\Pane\Pane.exe" --preload</c>)から exe のパスと残りの引数を取り出す。</summary>
    internal static (string ExePath, string Arguments) SplitCommand(string command)
    {
        string c = command.Trim();
        if (c.Length == 0) return ("", "");
        if (c[0] == '"')
        {
            int close = c.IndexOf('"', 1);
            if (close < 0) return (c[1..], "");
            return (c[1..close], c[(close + 1)..].Trim());
        }
        // 引用符が無い書き方。拡張子 .exe の直後までを exe のパスとみなす(空白を含むパスの引用符なしは、
        // Windows 自身も曖昧に扱うので、ここでは .exe で切れたところまでを見る)。
        int exe = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe >= 0) return (c[..(exe + 4)], c[(exe + 4)..].Trim());
        int space = c.IndexOf(' ');
        return space < 0 ? (c, "") : (c[..space], c[(space + 1)..].Trim());
    }

    /// <summary>
    /// StartupApproved\Run の値(バイト列)が「有効」か。先頭バイトの最下位ビットが 1 なら無効
    /// (タスクマネージャーで「無効」にすると 03 00 00 00…、有効は 02 00 00 00…。公開されている挙動)。
    /// 記録が無い・読めないときは null(有効として扱う)。
    /// </summary>
    internal static bool? ParseApprovedEnabled(byte[]? approvedValue)
    {
        if (approvedValue is null || approvedValue.Length == 0) return null;
        return (approvedValue[0] & 1) == 0;
    }

    private static string NormalizePath(string path) =>
        path.Trim().Replace('/', '\\').TrimEnd('\\');

    public static StartupRegistrationState Evaluate(string? registeredCommand, string? ownExePath, bool? approvedEnabled)
    {
        if (string.IsNullOrWhiteSpace(registeredCommand)) return StartupRegistrationState.NotRegistered;

        (string exe, string args) = SplitCommand(registeredCommand);
        if (!string.IsNullOrEmpty(ownExePath)
            && !string.Equals(NormalizePath(exe), NormalizePath(ownExePath), StringComparison.OrdinalIgnoreCase))
        {
            return StartupRegistrationState.OtherLocation;
        }
        if (!args.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Any(a => string.Equals(a, "--preload", StringComparison.OrdinalIgnoreCase)))
        {
            return StartupRegistrationState.MissingPreloadArgument;
        }
        if (approvedEnabled == false) return StartupRegistrationState.DisabledByWindows;
        return StartupRegistrationState.Registered;
    }

    /// <summary>設定画面に出す説明。正常なときは null(何も出さない)。</summary>
    public static string? DescribeForSettings(StartupRegistrationState state) => state switch
    {
        StartupRegistrationState.Registered => null,
        StartupRegistrationState.NotRegistered =>
            "登録されていません。このままではログオン時に起動しません。いちど外してから、もう一度チェックを入れてください。",
        StartupRegistrationState.OtherLocation =>
            "別の場所の Pane.exe が登録されています。このままでは、ログオン時にこの Pane は起動しません。いちど外してから、もう一度チェックを入れると、この Pane が登録されます。",
        StartupRegistrationState.MissingPreloadArgument =>
            "登録の内容が、常駐の起動になっていません。いちど外してから、もう一度チェックを入れてください。",
        StartupRegistrationState.DisabledByWindows =>
            "Windows 側で無効にされています。Windows の設定(アプリ → スタートアップ)で Pane をオンにしてください。",
        _ => null,
    };

    /// <summary>ログに残す1行(登録値は呼び出し側で短くしたものを渡す)。</summary>
    public static string DescribeForLog(StartupRegistrationState state, bool settingOn, string registeredCommandShort) =>
        $"スタートアップ登録: 設定={(settingOn ? "オン" : "オフ")}, 状態={state}, 登録値={(string.IsNullOrEmpty(registeredCommandShort) ? "(なし)" : registeredCommandShort)}";
}
