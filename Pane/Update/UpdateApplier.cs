namespace Pane.Update;

/// <summary>適用する役が外の世界に触れる口。テストでは差し替える。</summary>
internal interface IUpdateApplierHost
{
    /// <summary>更新の錠を取る。取れなければ null。Dispose で手放す。</summary>
    IDisposable? TryAcquireLock(string installDirectory);
    void SignalReady(string eventName);
    bool WaitForExit(int processId, TimeSpan timeout);
    /// <summary>導入先の中の実行ファイルから動いている、自分以外のプロセス(表示用の名前)。</summary>
    IReadOnlyList<string> ProcessesRunningFrom(string directory);
    void Start(string exePath, IReadOnlyList<string> arguments);
    void Notify(string message);
    void Sleep(TimeSpan duration);
    void Log(string message);
}

/// <summary>
/// 展開した新版の exe が受け持つ入れ替え。合図を出すまでの失敗は、旧版がまだ動いているので
/// 理由をファイルに残して終わる。合図を出したあとの失敗は、理由を知らせてから旧版を起動し直す。
/// </summary>
internal static class UpdateApplier
{
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan OtherProcessTimeout = TimeSpan.FromSeconds(15);

    /// <returns>終了コード(0 = 入れ替えた)。</returns>
    public static int Run(UpdateApplierArgs args, string newRoot, IUpdateApplierHost host, Action<string, string>? copy = null)
    {
        string exe = Path.Combine(args.Target, "Pane.exe");
        IDisposable? gate = null;
        bool ready = false;
        try
        {
            host.Log($"適用する役: 開始({args.From} → {args.To}, 導入先={args.Target})");
            gate = host.TryAcquireLock(args.Target) ?? throw new UpdateException("別の更新が進んでいるため、入れ替えません。");
            if (!File.Exists(exe)) throw new UpdateException("導入先に Pane.exe がありません。");
            if (PackageFiles.ReadInstalledList(args.Target) is null)
                throw new UpdateException("入れたファイルの一覧がないため、入れ替えません。");
            if (FolderReplacer.IsInterrupted(args.Target))
                throw new UpdateException(FolderReplacer.RecoveryInstructions(args.Target));
            if (!File.Exists(Path.Combine(newRoot, "Pane.exe")) || !File.Exists(Path.Combine(newRoot, "dist", "index.html")))
                throw new UpdateException("配布物に必要なファイルがありません。");

            host.SignalReady(args.ReadyEvent);
            ready = true;

            if (!host.WaitForExit(args.WaitPid, ExitTimeout))
                throw new UpdateException("Pane が終了しないため、入れ替えませんでした。");

            IReadOnlyList<string> others = host.ProcessesRunningFrom(args.Target);
            for (int waited = 0; others.Count > 0 && waited < OtherProcessTimeout.TotalSeconds; waited++)
            {
                host.Sleep(TimeSpan.FromSeconds(1));
                others = host.ProcessesRunningFrom(args.Target);
            }
            if (others.Count > 0)
                throw new UpdateException($"同じフォルダのプログラムがまだ動いているため、入れ替えませんでした（{string.Join("、", others)}）。終了してから、もう一度更新してください。");

            var relaunch = new List<string> { UpdateApplierArgs.UpdatedFromArg, args.From };
            relaunch.AddRange(args.Relaunch);
            FolderReplacer.Replace(args.Target, newRoot, copy);
            host.Log("適用する役: 入れ替えが完了した");

            // 錠を手放してから起動する(起動した側は、錠があると開かずに終わる)
            gate.Dispose();
            gate = null;
            try { host.Start(exe, relaunch); }
            catch (Exception ex)
            {
                host.Log($"適用する役: 新しい版を起動できない: {ex}");
                host.Notify($"新しい版に入れ替えましたが、起動できませんでした。Pane.exe を起動し直してください。\n\n場所: {args.Target}");
                return 1;
            }
            return 0;
        }
        catch (Exception ex)
        {
            host.Log($"適用する役: 失敗: {ex}");
            string reason = UpdateClient.Describe(ex);
            gate?.Dispose();
            if (!ready)
            {
                // 旧版はまだ動いている。理由を渡して終われば、旧版が画面に出す
                try { if (args.ResultFile.Length > 0) File.WriteAllText(args.ResultFile, reason); }
                catch (Exception writeError) { host.Log($"適用する役: 理由を書けない: {writeError.Message}"); }
                return 2;
            }

            // どの失敗でも、理由を知らせてから旧版を起動し直す
            host.Notify($"更新できませんでした。\n\n{reason}");
            try { host.Start(exe, args.Relaunch); }
            catch (Exception startError)
            {
                host.Log($"適用する役: 旧版を起動できない: {startError}");
                host.Notify($"Pane を起動し直せませんでした。\n\n{FolderReplacer.RecoveryInstructions(args.Target)}");
            }
            return 1;
        }
        finally
        {
            gate?.Dispose();
        }
    }
}
