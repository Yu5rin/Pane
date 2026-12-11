using Microsoft.Win32;

namespace Pane;

/// <summary>
/// PCログオン時にPaneを"--preload"付きで常駐起動するためのスタートアップ登録・解除を
/// HKEY_CURRENT_USER 配下にのみ行う(<see cref="FileAssociationService"/> と同じ流儀:
/// インストーラ無し、管理者権限不要)。設定画面のトグルからのみ呼び出す。自動登録は行わない。
///
/// 登録先は HKCU\Software\Microsoft\Windows\CurrentVersion\Run。値の名前は "Pane"、
/// 値の内容は "&lt;exeのフルパス&gt;" --preload とする(B-1)。
/// </summary>
internal static class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Pane";
    private const string PreloadArg = "--preload";

    private const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>今の登録の状態(レジストリを読んで、判定は <see cref="StartupRegistrationLogic"/> に任せる)。</summary>
    public static (StartupRegistrationState State, string RegisteredCommand) GetStatus()
    {
        string? command = null;
        bool? approvedEnabled = null;
        try
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            command = run?.GetValue(ValueName) as string;
            using RegistryKey? approved = Registry.CurrentUser.OpenSubKey(ApprovedKeyPath);
            approvedEnabled = StartupRegistrationLogic.ParseApprovedEnabled(approved?.GetValue(ValueName) as byte[]);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Logger.WriteException("スタートアップ登録を読めなかった", ex);
        }
        StartupRegistrationState state = StartupRegistrationLogic.Evaluate(command, Environment.ProcessPath, approvedEnabled);
        return (state, command ?? "");
    }

    /// <summary>設定画面に出す説明。正常なら空文字。</summary>
    public static string DescribeProblem() =>
        StartupRegistrationLogic.DescribeForSettings(GetStatus().State) ?? "";

    /// <summary>
    /// 起動時の記録。ログオン時に起動しなかった・アイコンが出なかったときに、登録が原因かどうかを
    /// ログだけで切り分けられるようにする(2026-12 の点検)。登録値のパスは既定ログでは短くする。
    /// </summary>
    public static void LogStatus(bool settingOn)
    {
        try
        {
            (StartupRegistrationState state, string command) = GetStatus();
            (string exe, string args) = StartupRegistrationLogic.SplitCommand(command);
            string shortCommand = exe.Length == 0 ? "" : PrivacyLogFormatter.ShortenPath(exe) + (args.Length > 0 ? " " + args : "");
            Logger.Write(StartupRegistrationLogic.DescribeForLog(state, settingOn, shortCommand));
            if (command.Length > 0) Logger.Debug($"スタートアップ登録の値(完全な形): {command}");
        }
        catch (Exception ex)
        {
            Logger.WriteException("スタートアップ登録の記録に失敗", ex);
        }
    }

    public static bool IsRegistered()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return key?.GetValue(ValueName) is string;
    }

    public static void Register()
    {
        try
        {
            // 単一ファイル発行(PublishSingleFile)ではAppContext.BaseDirectoryが実行のたびに
            // 自己展開される一時フォルダを指してしまうため、exeパスはEnvironment.ProcessPathから
            // 取得する(MainForm.ResolveDistPathと同じ理由)。
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Pane.exe");
            string command = $"\"{exePath}\" {PreloadArg}";

            using RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            key.SetValue(ValueName, command);
            Logger.Write($"StartupService.Register: {command}");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // 例外は握りつぶさずログへ残したうえで、呼び出し元(設定画面)にも伝播させて
            // ユーザーへエラーを表示させる。
            Logger.WriteException("StartupService.Register失敗", ex);
            throw;
        }
    }

    public static void Unregister()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            Logger.Write("StartupService.Unregister完了");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Logger.WriteException("StartupService.Unregister失敗", ex);
            throw;
        }
    }
}
