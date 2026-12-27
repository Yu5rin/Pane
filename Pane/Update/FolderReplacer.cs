namespace Pane.Update;

/// <summary>
/// 導入先のファイルを新しい版に入れ替える。
///   1. 「入れ替え中」の目印を書く
///   2. 一覧にあるものと上書きされるものを退避フォルダへ移す(利用者が足したファイルは触らない)
///   3. 新しいファイルを写し、一覧を書き直す
///   4. 目印と退避を消す
/// 途中で失敗したら全部戻す。戻せなかったときは目印と退避を残し、直し方を知らせる。
/// 実行中の exe も改名(移動)はできるので、同じボリューム内の移動で退避する。
/// </summary>
internal static class FolderReplacer
{
    public const string MarkerName = "update-in-progress.txt";
    public const string BackupFolderName = ".update-backup";
    private const string CompletedMark = "completed";

    /// <summary>目印が残っていて、入れ替えが途中で止まっているか。</summary>
    public static bool IsInterrupted(string installDirectory)
    {
        string marker = Path.Combine(installDirectory, MarkerName);
        try { return File.Exists(marker) && !File.ReadAllText(marker).StartsWith(CompletedMark, StringComparison.Ordinal); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    public static string RecoveryInstructions(string installDirectory) =>
        "更新が途中で止まっています。次のどちらかで直してください。\n\n" +
        $"・Pane を終了してから、{Path.Combine(installDirectory, BackupFolderName)} の中身を {installDirectory} へ上書きで戻し、" +
        $"{MarkerName} を削除する\n" +
        "・配布元から ZIP を取得して展開し、「インストール.cmd」でこのフォルダに入れ直す\n\n" +
        "設定などのデータ（data フォルダ）はそのまま残ります。";

    /// <summary>前回の入れ替えで残った退避と目印を片付ける。止まったままの入れ替えがあれば何もしない。</summary>
    public static void CleanupLeftovers(string installDirectory)
    {
        if (IsInterrupted(installDirectory)) return;
        TryDelete(Path.Combine(installDirectory, MarkerName));
        TryDeleteDirectory(Path.Combine(installDirectory, BackupFolderName));
    }

    /// <summary>
    /// 入れ替える。失敗したら元に戻してから例外を投げる。
    /// </summary>
    /// <param name="copy">ファイルを写す処理。テストで途中の失敗を起こすために差し替える。</param>
    public static void Replace(string installDirectory, string newRoot, Action<string, string>? copy = null)
    {
        copy ??= (from, to) => File.Copy(from, to, overwrite: false);

        List<string> installed = PackageFiles.ReadInstalledList(installDirectory)
            ?? throw new UpdateException("入れたファイルの一覧がないため、入れ替えません。");
        List<string> incoming = PackageFiles.Enumerate(newRoot);
        if (IsInterrupted(installDirectory))
            throw new UpdateException(RecoveryInstructions(installDirectory));

        string marker = Path.Combine(installDirectory, MarkerName);
        string backup = Path.Combine(installDirectory, BackupFolderName);
        // 目印が無い(か完了済みの)退避は、済んだ入れ替えの残り。残したまま進むと戻すときに混ざる
        if (Directory.Exists(backup)) Directory.Delete(backup, recursive: true);
        Directory.CreateDirectory(backup);
        File.WriteAllText(marker, $"updating\n{RecoveryInstructions(installDirectory)}\n");

        var moved = new List<string>();
        var created = new List<string>();
        try
        {
            var targets = installed.Concat(incoming).Append(PackageFiles.InstalledListName)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (string relative in targets)
            {
                string from = Path.Combine(installDirectory, relative);
                if (!File.Exists(from)) continue;
                string to = Path.Combine(backup, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Move(from, to);
                moved.Add(relative);
            }

            foreach (string relative in incoming)
            {
                string to = Path.Combine(installDirectory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                created.Add(relative); // 写している途中で失敗しても消せるよう、先に控える
                copy(Path.Combine(newRoot, relative), to);
            }
            created.Add(PackageFiles.InstalledListName);
            PackageFiles.WriteInstalledList(installDirectory, incoming);
        }
        catch (Exception ex)
        {
            List<string> failed = Restore(installDirectory, backup, moved, created);
            if (failed.Count > 0)
            {
                throw new UpdateException(
                    $"更新に失敗し、元に戻すこともできませんでした（{string.Join("、", failed.Take(5))}）。\n\n" +
                    RecoveryInstructions(installDirectory), ex);
            }
            TryDelete(marker);
            TryDeleteDirectory(backup);
            throw;
        }

        // ここから先の失敗は、済んだ入れ替えを失敗にしない。消せなかった目印は「完了」と書いておく
        try { File.WriteAllText(marker, CompletedMark); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        TryDelete(marker);
        TryDeleteDirectory(backup);
        PruneEmptyDirectories(installDirectory, installed);
    }

    /// <summary>戻せなかったファイルの相対パスを返す(空ならすべて戻った)。</summary>
    private static List<string> Restore(string installDirectory, string backup, List<string> moved, List<string> created)
    {
        var failed = new List<string>();
        foreach (string relative in created)
        {
            try { File.Delete(Path.Combine(installDirectory, relative)); }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        foreach (string relative in moved)
        {
            try { File.Move(Path.Combine(backup, relative), Path.Combine(installDirectory, relative), overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed.Add(relative); }
        }
        return failed;
    }

    /// <summary>古い版にだけあったファイルのフォルダが空になったら消す。中に何かあれば残す。</summary>
    private static void PruneEmptyDirectories(string installDirectory, List<string> installed)
    {
        var directories = installed
            .Select(p => Path.GetDirectoryName(p) ?? "")
            .Where(d => d.Length > 0)
            .Distinct()
            .OrderByDescending(d => d.Length);
        foreach (string relative in directories)
        {
            string path = Path.Combine(installDirectory, relative);
            try
            {
                if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
