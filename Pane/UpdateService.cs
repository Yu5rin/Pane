using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using Pane.Update;

namespace Pane;

/// <summary>画面に出す更新の設定。管理者の設定ファイルがあれば、そちらが利用者の設定に勝つ。</summary>
internal sealed record UpdateConfig(
    string SourceText, bool CheckOnStartup, bool ManagedSource, bool ManagedCheckOnStartup,
    bool Disabled, string? DisabledReason);

/// <summary>
/// 更新の確認・ダウンロード・適用する役の起動(仕様書 第4.1a節)。
/// 判断は Update フォルダの各クラス(通信と Windows の機能に依らない)が持ち、ここはそれを
/// Windows の機能(exe の版情報・名前付きイベント・プロセスの起動)につなぐ。
/// </summary>
internal static class UpdateService
{
    private static int _applyInProgress;

    /// <summary>更新の入口は複数ある(帯・設定画面・dist の修復)ので、進行中の印はここに1つだけ置く。</summary>
    internal static bool TryBeginApply() => Interlocked.CompareExchange(ref _applyInProgress, 1, 0) == 0;

    internal static void EndApply() => Interlocked.Exchange(ref _applyInProgress, 0);

    /// <summary>OS のプロキシ設定に従い、認証つきのプロキシにはサインイン中の資格情報で応える。</summary>
    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var handler = new SocketsHttpHandler
        {
            DefaultProxyCredentials = CredentialCache.DefaultCredentials,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            AutomaticDecompression = DecompressionMethods.All,
        };
        var client = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.Add("User-Agent", "Pane-Updater");
        return client;
    });

    private static UpdateClient Client => new(Http.Value, Logger.Write);

    public static string InstallDirectory => Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "";

    public static UpdateVersion CurrentVersion =>
        UpdateVersion.TryParse(SettingsBridge.DetectAppVersion(), out UpdateVersion v) ? v : default;

    /// <summary>v1.6.1 までの設定を引き継ぐ。起動時に一度だけ呼ぶ。</summary>
    public static void MigrateSettings()
    {
        try
        {
            if (SettingsService.Load().UpdateSource is not null) return;
            SettingsService.Update(s =>
            {
                (s.UpdateSource, s.CheckUpdateOnStartup) =
                    UpdateSettingsMigration.Migrate(s.UpdateCheckUrl, s.CheckUpdateOnStartup);
            });
            Logger.Write("更新の設定を引き継いだ");
        }
        catch (Exception ex)
        {
            Logger.WriteException("更新の設定の引き継ぎに失敗(次の起動でまた試す)", ex);
        }
    }

    public static UpdateConfig Config(AppSettings settings)
    {
        (string source, bool check) = settings.UpdateSource is { } s
            ? (s, settings.CheckUpdateOnStartup)
            : UpdateSettingsMigration.Migrate(settings.UpdateCheckUrl, settings.CheckUpdateOnStartup);

        UpdatePolicy? policy = UpdatePolicy.Load(InstallDirectory);
        if (policy is null) return new UpdateConfig(source, check, false, false, false, null);

        string? reason = policy.Broken
            ? $"管理者の設定ファイル（{UpdatePolicy.FileName}）を読めないため、更新を止めています。"
            : policy.Disabled ? $"更新は管理者の設定（{UpdatePolicy.FileName}）で止められています。" : null;
        return new UpdateConfig(
            policy.Source ?? source, policy.CheckOnStartup ?? check,
            policy.Source is not null, policy.CheckOnStartup is not null,
            policy.Disabled, reason);
    }

    /// <summary>新しい版があるかを調べる。例外は投げない。</summary>
    public static async Task<UpdateCheck> CheckAsync(AppSettings settings, bool forRepair = false)
    {
        UpdateConfig config = Config(settings);
        if (config.Disabled) return new UpdateCheck(UpdateCheckStatus.Error, null, config.DisabledReason!);
        UpdateSource source;
        try { source = UpdateSource.Parse(config.SourceText); }
        catch (UpdateException ex) { return new UpdateCheck(UpdateCheckStatus.Error, null, ex.Message); }

        LogNetworkEnvironmentOnce(source);
        UpdateCheck result = await Client.CheckAsync(source, CurrentVersion, forRepair);
        Logger.Write($"更新の確認: {result.Status} {result.Release?.Version} {(result.Status == UpdateCheckStatus.Error ? result.Message : "")}");
        return result;
    }

    /// <summary>「配布元を開く」で開く場所。確認先が使えなければ null。</summary>
    public static string? HomeUrl(AppSettings settings)
    {
        try { return UpdateSource.Parse(Config(settings).SourceText).HomeUrl; }
        catch (UpdateException) { return null; }
    }

    /// <summary>自分で入れ替えられない理由。入れ替えられるなら null。</summary>
    public static string? CannotInstallReason()
    {
#if DEBUG
        return "開発ビルドのため、自分では入れ替えません。";
#else
        string directory = InstallDirectory;
        if (!string.Equals(Path.GetFileName(Environment.ProcessPath), "Pane.exe", StringComparison.OrdinalIgnoreCase))
            return "Pane.exe から起動していないため、自分では入れ替えられません。";
        if (!CanWrite(directory))
            return $"Pane が置かれている場所（{directory}）へ書き込めないため、自分では入れ替えられません。";
        if (Pane.Update.PackageFiles.ReadInstalledList(directory) is null)
            return "入れたファイルの一覧（installed-files.txt）がないため、自分では入れ替えられません。" +
                   "配布元の ZIP を展開して「インストール.cmd」でこのフォルダに入れ直すと、次から更新できます。";
        if (FolderReplacer.IsInterrupted(directory))
            return FolderReplacer.RecoveryInstructions(directory);
        return null;
#endif
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            string probe = Path.Combine(folder, $".pane-write-test-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Write($"更新: 導入先へ書き込めない: {ex.GetType().Name}");
            return false;
        }
    }

    private static string UpdatesDirectory => Path.Combine(AppDataPaths.LegacyRoot, "updates");

    /// <summary>ダウンロードして照合し、展開して中身を確かめる。</summary>
    public static async Task<PreparedUpdate> PrepareAsync(AppSettings settings, UpdateRelease release, IProgress<int>? progress)
    {
        UpdateSource source = UpdateSource.Parse(Config(settings).SourceText);
        string work = Path.Combine(UpdatesDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            string zip = Path.Combine(work, "Pane-update.zip");
            await Client.DownloadAsync(source, release, zip, progress);
            string extracted = Path.Combine(work, "new");
            string newRoot = await Task.Run(() =>
            {
                ZipFile.ExtractToDirectory(zip, extracted);
                File.Delete(zip);
                // 配布 ZIP は「Pane-vX.Y.Z-win-x64/」という1階層を挟む。構造が変わっても動くよう探す
                string exe = Directory.EnumerateFiles(extracted, "Pane.exe", SearchOption.AllDirectories)
                    .FirstOrDefault(e => File.Exists(Path.Combine(Path.GetDirectoryName(e)!, "dist", "index.html")))
                    ?? throw new UpdateException("配布物の中に Pane.exe と dist がありません。");
                string? fileVersion = FileVersionInfo.GetVersionInfo(exe).ProductVersion;
                if (!UpdateVersion.TryParse(fileVersion, out UpdateVersion found) || found.CompareTo(release.Version) != 0)
                    throw new UpdateException($"配布物の版（{fileVersion}）が、知らせた版（{release.Version}）と違うため中止しました。");
                return Path.GetDirectoryName(exe)!;
            });
            return new PreparedUpdate(release.Version, work, newRoot);
        }
        catch
        {
            Discard(work);
            throw;
        }
    }

    public static void Discard(string workDirectory)
    {
        try { if (Directory.Exists(workDirectory)) Directory.Delete(workDirectory, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Debug($"更新: 作業フォルダを消せない: {ex.GetType().Name}");
        }
    }

    /// <summary>
    /// 展開した新版を「適用する役」として起動し、引き受けた合図を待つ。
    /// </summary>
    /// <returns>引き受けられたら null(呼び出し元はすぐ終了すること)。だめなら理由。</returns>
    public static async Task<string?> LaunchApplierAsync(PreparedUpdate prepared, bool stayResident)
    {
        string eventName = UpdateApplierArgs.ReadyEventPrefix + Guid.NewGuid().ToString("N");
        string resultFile = Path.Combine(prepared.WorkDirectory, "result.txt");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, eventName);
        var args = new UpdateApplierArgs(
            InstallDirectory, Environment.ProcessId, eventName, AppDataPaths.Root, resultFile,
            CurrentVersion.ToString(), prepared.Version.ToString(),
            stayResident ? new[] { UpdateRestartLogic.StayResidentArg } : Array.Empty<string>());

        var start = new ProcessStartInfo(Path.Combine(prepared.NewRoot, "Pane.exe"))
        {
            UseShellExecute = false,
            WorkingDirectory = prepared.WorkDirectory,
        };
        foreach (string a in args.ToArguments()) start.ArgumentList.Add(a);

        Logger.Write($"更新: 適用する役を起動する({args.From} → {args.To})");
        using Process process = Process.Start(start) ?? throw new UpdateException("適用する役を起動できませんでした。");

        // 新しい版のウィンドウが背面に開かないよう、前に出る権利を適用する役へ渡す
        SingleInstance.TryAllowSetForegroundWindow(process.Id);

        // 合図を受けるまで終了しない(「しばらく生きているから大丈夫」とは判断しない)
        var stopwatch = Stopwatch.StartNew();
        while (!await Task.Run(() => ready.WaitOne(200)))
        {
            if (process.HasExited)
            {
                string reason = File.Exists(resultFile) ? File.ReadAllText(resultFile) : "適用する役が起動してすぐ終了しました。";
                Logger.Warn($"更新: 適用する役が引き受けずに終了した(終了コード {process.ExitCode}): {reason}");
                return reason;
            }
            if (stopwatch.Elapsed > TimeSpan.FromSeconds(120))
            {
                // 合図の前は何も変えていないので、止めてよい(自分が起動したプロセスだけ)
                try { process.Kill(); process.WaitForExit(5000); }
                catch (Exception ex) { Logger.WriteException("更新: 適用する役を止められない", ex); }
                return "適用する役が応答しませんでした。";
            }
        }
        return null;
    }

    /// <summary>途中で止まった入れ替えを、更新の錠を持って退避から戻す。</summary>
    public static bool TryRecoverInterrupted()
    {
        try
        {
            using var mutex = new Mutex(false, SingleInstance.UpdateMutexName(InstallDirectory));
            try { if (!mutex.WaitOne(0)) return false; }
            catch (AbandonedMutexException) { }
            try { return FolderReplacer.TryRecover(InstallDirectory); }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception ex)
        {
            Logger.WriteException("更新: 途中で止まった入れ替えを戻せない", ex);
            return false;
        }
    }

    /// <summary>前回の更新の作業フォルダ・退避を片付ける。起動時に裏で呼ぶ。</summary>
    public static void CleanupLeftovers()
    {
        LegacyUpdateCleanup.CleanupLeftovers();
        try
        {
            FolderReplacer.CleanupLeftovers(InstallDirectory);
            if (!Directory.Exists(UpdatesDirectory)) return;
            foreach (string directory in Directory.EnumerateDirectories(UpdatesDirectory))
            {
                // 使っている最中かもしれないので、1時間以上経ったものだけ
                if (Directory.GetCreationTimeUtc(directory) < DateTime.UtcNow - TimeSpan.FromHours(1)) Discard(directory);
            }
        }
        catch (Exception ex)
        {
            Logger.Debug($"更新: 後片付けに失敗(次回また試す): {ex.GetType().Name}");
        }
    }

    private static bool _networkEnvironmentLogged;

    /// <summary>通信がプロキシを通るのかを、この起動で1回だけログに残す(社内での切り分け用)。</summary>
    private static void LogNetworkEnvironmentOnce(UpdateSource source)
    {
        if (_networkEnvironmentLogged || source.Kind == UpdateSourceKind.Folder) return;
        _networkEnvironmentLogged = true;
        try
        {
            var target = new Uri(source.Location);
            Uri? via = HttpClient.DefaultProxy.GetProxy(target);
            Logger.Write(via is null
                ? $"更新の通信: プロキシを経由しない(宛先 {target.Host})"
                : $"更新の通信: プロキシを経由する({via.Host}:{via.Port}, 宛先 {target.Host})");
        }
        catch (Exception ex)
        {
            Logger.Debug($"更新の通信: 経路を調べられなかった: {ex.GetType().Name}");
        }
    }
}
