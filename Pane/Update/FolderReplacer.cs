namespace Pane.Update;

/// <summary>
/// 導入先のファイルを新しい版に入れ替える。
///   1. 「入れ替え中」の目印を書く
///   2. 新しい Pane.exe を別名(Pane.exe.update-new)で写しておく
///   3. 一覧にあるものと上書きされるものを退避フォルダへ移し、新しいファイルを写して一覧を書き直す
///   4. 最後に Pane.exe を退避へ写してから、上書きの改名1回で差し替える。どの時点で電源が落ちても、
///      導入先には起動できる Pane.exe がある
///   5. 目印と退避を消す。一覧に無かった利用者のファイルと重なったものは「.user-backup」を付けて残す
/// 途中で失敗したら全部戻す。戻せなかったときは目印と退避を残し、直し方を知らせる。
/// 電源断などで止まったときは、次の起動が <see cref="TryRecover"/> で戻す。
/// 実行中の exe も改名(移動)はできるので、同じボリューム内の移動で退避する。
/// </summary>
internal static class FolderReplacer
{
    public const string MarkerName = "update-in-progress.txt";
    public const string BackupFolderName = ".update-backup";
    public const string StagedExeName = "Pane.exe.update-new";
    public const string UserBackupSuffix = ".user-backup";
    private const string ExeName = "Pane.exe";

    /// <summary>退避フォルダに書く「これから写すファイル」。あれば退避は終わっていて、同じ名前は写した新版。</summary>
    private const string IncomingListName = ".incoming";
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
        TryDelete(Path.Combine(installDirectory, StagedExeName));
        TryDeleteDirectory(Path.Combine(installDirectory, BackupFolderName));
    }

    /// <summary>
    /// 途中で止まった入れ替えを、退避から戻す。起動した直後(画面の部品を読み込む前)に、更新の錠を
    /// 持って呼ぶこと。退避が無い(インストール用スクリプトが途中で止まった)ときは何もしない。
    /// </summary>
    /// <returns>直せたら true。</returns>
    public static bool TryRecover(string installDirectory)
    {
        string backup = Path.Combine(installDirectory, BackupFolderName);
        if (!IsInterrupted(installDirectory) || !Directory.Exists(backup)) return false;

        string exe = Path.Combine(installDirectory, ExeName);
        // Pane.exe の差し替えは最後なので、差し替わっていれば他はすべて写し終えている
        bool swapped = File.Exists(Path.Combine(backup, ExeName)) && File.Exists(exe)
            && !File.Exists(Path.Combine(installDirectory, StagedExeName));
        try
        {
            if (swapped)
            {
                // 入れ替えは済んでいる。利用者のファイルを残すところだけをやり直す
                if (PackageFiles.ReadInstalledList(backup) is { } previous)
                    KeepUserFiles(installDirectory, backup, BackupFiles(backup), previous);
            }
            else
            {
                string incomingList = Path.Combine(backup, IncomingListName);
                if (File.Exists(incomingList))
                {
                    // 写しかけの新版を消す。残すと、次の更新で利用者のファイルと取り違える
                    foreach (string relative in File.ReadAllLines(incomingList).Where(PackageFiles.IsSafeRelativePath))
                    {
                        string path = Path.Combine(installDirectory, relative);
                        ClearReadOnly(path);
                        if (File.Exists(path)) File.Delete(path);
                    }
                }
                foreach (string relative in BackupFiles(backup))
                {
                    string to = Path.Combine(installDirectory, relative);
                    // 差し替え前なので、残っている Pane.exe は旧版そのもの(いま動いているので上書きもできない)
                    if (string.Equals(relative, ExeName, StringComparison.OrdinalIgnoreCase) && File.Exists(to)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    ClearReadOnly(to);
                    File.Move(Path.Combine(backup, relative), to, overwrite: true);
                }
            }
            File.WriteAllText(Path.Combine(installDirectory, MarkerName), CompletedMark);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        CleanupLeftovers(installDirectory);
        return true;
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
        string staged = Path.Combine(installDirectory, StagedExeName);
        // 目印が無い(か完了済みの)退避は、済んだ入れ替えの残り。残したまま進むと戻すときに混ざる
        DeleteTree(backup);
        Directory.CreateDirectory(backup);
        File.WriteAllText(marker, $"updating\n{RecoveryInstructions(installDirectory)}\n");

        var moved = new List<string>();
        var created = new List<string>();
        bool hasExe = incoming.Contains(ExeName, StringComparer.OrdinalIgnoreCase);
        void MoveAway(string relative)
        {
            string from = Path.Combine(installDirectory, relative);
            if (!File.Exists(from)) return;
            string to = Path.Combine(backup, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(from, to);
            moved.Add(relative);
        }
        try
        {
            if (hasExe)
            {
                TryDelete(staged);
                created.Add(StagedExeName);
                copy(Path.Combine(newRoot, ExeName), staged);
            }

            var targets = installed.Concat(incoming).Append(PackageFiles.InstalledListName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(r => !hasExe || !string.Equals(r, ExeName, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (string relative in targets) MoveAway(relative);
            File.WriteAllLines(Path.Combine(backup, IncomingListName),
                incoming.Where(r => !hasExe || !string.Equals(r, ExeName, StringComparison.OrdinalIgnoreCase)));

            foreach (string relative in incoming)
            {
                if (hasExe && string.Equals(relative, ExeName, StringComparison.OrdinalIgnoreCase)) continue;
                string to = Path.Combine(installDirectory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                created.Add(relative); // 写している途中で失敗しても消せるよう、先に控える
                copy(Path.Combine(newRoot, relative), to);
            }
            created.Add(PackageFiles.InstalledListName);
            PackageFiles.WriteInstalledList(installDirectory, incoming);

            if (hasExe)
            {
                // ここが最後の失敗しうる段。上書きの改名は1回で済むので、失敗すれば旧版の exe のまま
                string exe = Path.Combine(installDirectory, ExeName);
                if (File.Exists(exe))
                {
                    File.Copy(exe, Path.Combine(backup, ExeName), overwrite: true);
                    ClearReadOnly(exe);
                }
                File.Move(staged, exe, overwrite: true);
            }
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
        KeepUserFiles(installDirectory, backup, moved, installed);
        TryDeleteDirectory(backup);
        PruneEmptyDirectories(installDirectory, installed);
    }

    /// <summary>一覧に無かった(利用者が置いた)のに新版と同じ名前だったファイルは、別の名前で残す。</summary>
    private static void KeepUserFiles(string installDirectory, string backup, List<string> moved, List<string> installed)
    {
        var known = new HashSet<string>(installed, StringComparer.OrdinalIgnoreCase) { PackageFiles.InstalledListName, ExeName };
        foreach (string relative in moved.Where(r => !known.Contains(r)))
        {
            string to = Path.Combine(installDirectory, relative + UserBackupSuffix);
            for (int i = 2; File.Exists(to); i++) to = Path.Combine(installDirectory, $"{relative}{UserBackupSuffix}{i}");
            try { File.Move(Path.Combine(backup, relative), to); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static List<string> BackupFiles(string backup)
        => Directory.GetFiles(backup, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(backup, f).Replace('\\', '/'))
            .Where(f => f != IncomingListName)
            .ToList();

    private static void ClearReadOnly(string path)
    {
        if (File.Exists(path)) File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
    }

    /// <summary>読み取り専用のファイルがあっても消す(残ると、次の入れ替えが毎回失敗する)。</summary>
    private static void DeleteTree(string path)
    {
        if (!Directory.Exists(path)) return;
        foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories)) ClearReadOnly(file);
        Directory.Delete(path, recursive: true);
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
        try { DeleteTree(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
