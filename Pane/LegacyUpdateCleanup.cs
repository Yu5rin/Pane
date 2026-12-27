using System.Diagnostics;

namespace Pane;

/// <summary>
/// v1.6.1 までの更新処理(本体が自分で exe と dist を入れ替える方式)のあとに起動されたときの後片付け。
///
/// 配り終えた版は、今も古いやり方でこの版を入れに来る。起動引数 --after-update と、
/// 退避ファイル(*.pane-old)・完了の印の扱いは、旧版が配られている間は残す。
/// </summary>
internal static class LegacyUpdateCleanup
{
    /// <summary>旧版が退避した古いファイルに付けていた拡張子。</summary>
    private const string BackupSuffix = ".pane-old";

    /// <summary>
    /// 更新で置き換えられた古いプロセスが終わるのを待つ(--after-update)。
    ///
    /// 待つのはWebView2の初期化より前、多重起動のMutexを取るより前。古い側の
    /// WebView2の子プロセス群とMutexが残っているうちに先へ進むと、初期化が返って
    /// こなくなったり「既に起動中」と誤判定したりする(旧版の更新処理)。
    ///
    /// 相手が既に終わっていれば即座に戻る。何らかの理由で終わらない場合も、
    /// 起動できないままになるよりは進んだほうがよいので、上限を設けて打ち切る。
    /// </summary>
    public static void WaitForPreviousProcessExit(int processId)
    {
        const int TimeoutMs = 15000;
        try
        {
            using Process previous = Process.GetProcessById(processId);
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            if (previous.WaitForExit(TimeoutMs))
            {
                Logger.Write($"更新: 前のPane(PID={processId})の終了を確認した({stopwatch.ElapsedMilliseconds}ms)");
            }
            else
            {
                Logger.Warn($"更新: 前のPane(PID={processId})が{TimeoutMs}ms待っても終わらないため、待たずに続行する");
            }
        }
        catch (ArgumentException)
        {
            // 既に終了している(GetProcessByIdが見つけられない)。待つ必要は無い。
            Logger.Write($"更新: 前のPane(PID={processId})は既に終了していた");
        }
        catch (Exception ex)
        {
            Logger.WriteException($"更新: 前のPane(PID={processId})の終了待ちに失敗(続行する)", ex);
        }
    }

    /// <summary>
    /// 「たった今更新された」とみなす猶予。これを過ぎた退避ファイルは、消しそこねた
    /// 古い残骸として扱う(下の<see cref="TryGetReplacementTimeUtc"/>参照)。
    /// </summary>
    private static readonly TimeSpan JustUpdatedWindow = TimeSpan.FromMinutes(5);

    /// <summary>
    /// 直前に更新が行われた形跡があれば、その入れ替えが起きた時刻を返す(無ければnull)。
    ///
    /// v1.6.1 までの更新処理が退避したファイルは、次の起動で
    /// <see cref="CleanupLeftovers"/>が消すまで残る。つまり起動時にこれが在るということは、
    /// 「更新のあと初めての起動」だと判断できる。
    ///
    /// ただし、何らかの理由で削除が失敗し続けると残骸がずっと居座ることになる。それを
    /// 「更新直後」と見なしてしまうと、通常の多重起動(2枚目のウィンドウを開く等)のたびに
    /// 他プロセスの終了を待って何秒も足止めしてしまう。そうならないよう、置かれてから
    /// <see cref="JustUpdatedWindow"/>以内のものだけを対象にする。
    ///
    /// 戻り値の時刻は、待つ相手を絞り込むためにも使う
    /// (<see cref="UpdateProcessWaitPolicy"/>参照)。
    /// </summary>
    private static DateTime? TryGetReplacementTimeUtc(string folder)
    {
        DateTime threshold = DateTime.UtcNow - JustUpdatedWindow;

        // 退避ファイルの時刻。退避する側(ApplyUpdate)が「今」に直しているのが前提だが、
        // その処理が無い版(v1.0.6以前)から更新された場合は元のビルド日時のままになる。
        // そのため、これだけに頼らず下の判定も併せて見る。
        string exeBackup = Path.Combine(folder, "Pane.exe" + BackupSuffix);
        bool exeBackupExists = File.Exists(exeBackup);
        DateTime? newest = exeBackupExists ? File.GetLastWriteTimeUtc(exeBackup) : null;

        string distBackup = Path.Combine(folder, "dist" + BackupSuffix);
        bool distBackupExists = Directory.Exists(distBackup);
        if (distBackupExists)
        {
            DateTime distTime = Directory.GetLastWriteTimeUtc(distBackup);
            if (newest is null || distTime > newest.Value) newest = distTime;
        }

        if (newest is DateTime backupTime && backupTime > threshold) return backupTime;

        // 退避ファイルが在るのに時刻が古い場合の受け皿。いま動いている自分自身が、
        // ついさっき置かれたファイルかどうかを見る。入れ替えはFile.Copyで新しく作るため、
        // 更新直後であれば作成時刻が「今」になっている。
        if (!exeBackupExists && !distBackupExists) return null;
        try
        {
            string? self = Environment.ProcessPath;
            if (self is null) return null;
            DateTime created = File.GetCreationTimeUtc(self);
            return created > threshold ? created : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 更新直後の起動で、入れ替えられた古いPaneがまだ動いていれば、その終了を待つ。
    ///
    /// 旧版の更新処理は起動する側が新しい側へPIDを伝える仕組み(--after-update)
    /// だが、それが効くのは「更新を実行する側」にこの仕組みが入っている場合だけ。
    /// v1.0.5からv1.0.6へ更新したときのように、古い側にまだ無い版から起動されると
    /// 引数は渡ってこない。実機ではそれで新しい側のWebView2の初期化が返らなくなった。
    ///
    /// そこで、引数に頼らず自分で気づけるようにしておく。判断材料は2つ。
    ///   ・退避ファイルが残っている(=更新のあと初めての起動)
    ///   ・同じ場所のPane.exeで動いている別のプロセスがいる
    /// 両方そろったときだけ待つ。通常の多重起動(2枚目のウィンドウを開く等)では
    /// 退避ファイルが無いので、ここで待たされることはない。
    /// </summary>
    public static void WaitForPreviousProcessExitAfterUpdate()
    {
        try
        {
            string? folder = Path.GetDirectoryName(Environment.ProcessPath ?? "");
            if (string.IsNullOrEmpty(folder)) return;
            if (TryGetReplacementTimeUtc(folder) is not DateTime replacedAtUtc) return;

            int selfId = Environment.ProcessId;
            Process[] candidates = Process.GetProcessesByName("Pane");
            try
            {
                foreach (Process other in candidates)
                {
                    if (other.Id == selfId) continue;
                    // 別の場所に置かれたPaneは無関係なので、実行ファイルの場所で絞る。
                    // MainModuleは権限等で読めないことがあるため、読めなければ対象外にする。
                    string? otherPath = TryGetProcessPath(other);
                    if (otherPath is null) continue;
                    if (!string.Equals(Path.GetDirectoryName(otherPath), folder, StringComparison.OrdinalIgnoreCase)) continue;

                    // 入れ替えより後に起動した相手は現役の常駐プロセスであって、
                    // 入れ替えられた古いプロセスではない(UpdateProcessWaitPolicy参照)。
                    DateTime? otherStartUtc = TryGetProcessStartTimeUtc(other);
                    if (!UpdateProcessWaitPolicy.ShouldWait(replacedAtUtc, otherStartUtc))
                    {
                        Logger.Write($"更新直後の起動: 同じ場所のPane(PID={other.Id})は入れ替えより後に起動しているので待たない");
                        continue;
                    }

                    Logger.Write($"更新直後の起動: 同じ場所の古いPane(PID={other.Id})がまだ動いているので終了を待つ");
                    WaitForPreviousProcessExit(other.Id);
                }
            }
            finally
            {
                foreach (Process p in candidates) p.Dispose();
            }
        }
        catch (Exception ex)
        {
            // 待てなくても起動は続ける(待つのはあくまで安全側の措置)。
            Logger.WriteException("更新直後の起動: 古いPaneの確認に失敗(続行する)", ex);
        }
    }

    private static string? TryGetProcessPath(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch { return null; }
    }

    /// <summary>プロセスの起動時刻(UTC)。権限等で読めなければnull。</summary>
    private static DateTime? TryGetProcessStartTimeUtc(Process process)
    {
        try { return process.StartTime.ToUniversalTime(); }
        catch { return null; }
    }

    /// <summary>
    /// 前回の更新で退避したファイルを削除する。起動時に一度だけ呼ぶ。
    ///
    /// 更新直後の起動では、まだ古いプロセスが終了しきっていないことがある。その場合は
    /// 削除に失敗するが、次の起動でまた試すので放置してよい(エラーとして騒がない)。
    ///
    /// 削除してよいかどうかは<see cref="UpdateLeftoverPolicy"/>の判定に従う。完了マーカーが
    /// 無い(=前回の入れ替えがdistのコピー途中などで力尽きた)場合は、消してしまうと
    /// 復旧の材料が無くなるため、退避ファイルには一切触れない
    /// (docs/調査記録/点検-機能と動作.md「更新の入れ替え途中の電源断で復旧不能」)。
    /// </summary>
    public static void CleanupLeftovers()
    {
        try
        {
            string? folder = Path.GetDirectoryName(Environment.ProcessPath ?? "");
            if (string.IsNullOrEmpty(folder)) return;

            string exeBackup = Path.Combine(folder, "Pane.exe" + BackupSuffix);
            string distBackup = Path.Combine(folder, "dist" + BackupSuffix);
            string marker = Path.Combine(folder, UpdateLeftoverPolicy.CompletionMarkerFileName);

            bool exeBackupExists = File.Exists(exeBackup);
            bool distBackupExists = Directory.Exists(distBackup);
            bool markerExists = File.Exists(marker);

            // マーカーが無い場合の追加の手がかり(UpdateLeftoverPolicy.Decideの説明を参照)。
            DateTime? backupTimeUtc = TryGetBackupTimeUtc(exeBackup, exeBackupExists, distBackup, distBackupExists);
            TimeSpan? backupAge = backupTimeUtc is DateTime t ? DateTime.UtcNow - t : null;
            bool currentExeIsNewer = backupTimeUtc is DateTime bt && IsCurrentExeNewerThan(bt);

            switch (UpdateLeftoverPolicy.Decide(
                exeBackupExists, distBackupExists, markerExists, backupAge, currentExeIsNewer))
            {
                case UpdateLeftoverPolicy.Action.DeleteBackups:
                    bool removed = false;
                    if (exeBackupExists) removed |= TryDelete(exeBackup);
                    if (distBackupExists) removed |= TryDeleteDirectory(distBackup);
                    TryDelete(marker);
                    if (removed) Logger.Write("更新: 前回の更新で退避した古いファイルを削除した");
                    break;

                case UpdateLeftoverPolicy.Action.DeleteStaleBackups:
                    // 完了マーカーが無い版で更新した環境の残骸。入れ替えは実際には
                    // 終わっているので、警告を出さずに片付ける。
                    bool staleRemoved = false;
                    if (exeBackupExists) staleRemoved |= TryDelete(exeBackup);
                    if (distBackupExists) staleRemoved |= TryDeleteDirectory(distBackup);
                    if (staleRemoved) Logger.Write("更新: 古い版で更新したときの退避ファイルを削除した");
                    break;

                case UpdateLeftoverPolicy.Action.KeepBackups:
                    // 前回の入れ替えが完了しないまま終わっている。distが欠けている可能性が高いが、
                    // 退避ファイル(dist.pane-old等)さえ残っていれば手動で戻せるので、
                    // ここでは消さずに警告だけ残す(自動での戻し入れはしない: 実行中のexeを
                    // 自分自身で書き換える操作になり、かえって危険なため)。
                    Logger.Warn("更新: 前回の入れ替えが完了しないまま終了した形跡があるため、" +
                                "退避ファイル(*.pane-old)は削除せずに残す");
                    break;

                case UpdateLeftoverPolicy.Action.None:
                default:
                    // 退避ファイルは無いが、マーカーだけ残っていれば掃除しておく
                    // (通常は無いはずの組み合わせだが、念のため)。
                    if (markerExists) TryDelete(marker);
                    break;
            }

            CleanupTempFolders();
        }
        catch (Exception ex)
        {
            Logger.Debug($"更新: 退避ファイルの掃除に失敗(次回また試す): {ex.GetType().Name}");
        }
    }

    /// <summary>退避ファイルが置かれた時刻(UTC)。両方あれば新しいほう。読めなければnull。</summary>
    private static DateTime? TryGetBackupTimeUtc(string exeBackup, bool exeBackupExists, string distBackup, bool distBackupExists)
    {
        try
        {
            DateTime? newest = exeBackupExists ? File.GetLastWriteTimeUtc(exeBackup) : null;
            if (distBackupExists)
            {
                DateTime distTime = Directory.GetLastWriteTimeUtc(distBackup);
                if (newest is null || distTime > newest.Value) newest = distTime;
            }
            return newest;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>いま動いているexeが、指定時刻より後に置かれたものか。読めなければfalse(安全側)。</summary>
    private static bool IsCurrentExeNewerThan(DateTime timeUtc)
    {
        try
        {
            string? self = Environment.ProcessPath;
            return self is not null && File.GetCreationTimeUtc(self) > timeUtc;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 更新に使った一時フォルダ(<c>%TEMP%\pane-update-*</c>)のうち、残っているものを消す。
    ///
    /// 通常は入れ替えの直後に消えるが、その前に落ちた場合などは残る。1つあたり数百MBに
    /// なるので、起動のたびに拾って片付ける。今まさに別のPaneが使っている最中かもしれない
    /// ため、置かれてから1時間以上経ったものだけを対象にする。
    /// </summary>
    private static void CleanupTempFolders()
    {
        try
        {
            DateTime threshold = DateTime.UtcNow - TimeSpan.FromHours(1);
            int removed = 0;
            long freed = 0;
            foreach (string dir in Directory.EnumerateDirectories(Path.GetTempPath(), "pane-update-*"))
            {
                try
                {
                    if (Directory.GetCreationTimeUtc(dir) > threshold) continue;
                    long size = MeasureDirectorySize(dir);
                    if (!TryDeleteDirectory(dir)) continue;
                    removed++;
                    freed += size;
                }
                catch (Exception ex)
                {
                    Logger.Debug($"更新: 一時フォルダの削除に失敗({dir}): {ex.GetType().Name}");
                }
            }
            if (removed > 0)
            {
                Logger.Write($"更新: 残っていた一時フォルダを{removed}個削除した(約{freed / (1024 * 1024)}MB)");
            }
        }
        catch (Exception ex)
        {
            Logger.Debug($"更新: 一時フォルダの掃除に失敗(次回また試す): {ex.GetType().Name}");
        }
    }

    private static long MeasureDirectorySize(string dir)
    {
        try
        {
            long total = 0;
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(file).Length; } catch { /* 消えた等は数えない */ }
            }
            return total;
        }
        catch
        {
            return 0;
        }
    }

    private static bool TryDelete(string path)
    {
        try { if (File.Exists(path)) { File.Delete(path); return true; } }
        catch { /* 掴まれている等。次回に持ち越す */ }
        return false;
    }

    private static bool TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); return true; } }
        catch { /* 同上 */ }
        return false;
    }
}
