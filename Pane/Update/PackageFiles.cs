namespace Pane.Update;

/// <summary>
/// 「入れたファイルの一覧」(exe の横の installed-files.txt)。インストール用スクリプト
/// (scripts/distribution/installer.ps1)と入れ替えの処理が書き、入れ替えはここにあるものと
/// 上書きされるものだけを扱う。利用者が足したファイルは一覧に無いので触らない。
///
/// 形式は、UTF-8 の 1 行に 1 ファイル、導入先からの相対パス(区切りは "/")。"#" で始まる行と空行は飛ばす。
/// 形を変えるときは installer.ps1 も合わせる。
/// </summary>
internal static class PackageFiles
{
    public const string InstalledListName = "installed-files.txt";

    /// <summary>利用者の設定やログを置くフォルダ。一覧にあっても触らない。</summary>
    public const string DataFolderName = "data";

    /// <summary>一覧を読む。無い・読めない・外を指す名前があるときは null(自分で入れ替えない)。</summary>
    public static List<string>? ReadInstalledList(string installDirectory)
    {
        string path = Path.Combine(installDirectory, InstalledListName);
        try
        {
            if (!File.Exists(path)) return null;
            var list = new List<string>();
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim().TrimStart('\uFEFF').Trim().Replace('\\', '/');
                if (line.Length == 0 || line.StartsWith('#')) continue;
                if (!IsSafeRelativePath(line)) return null;
                list.Add(line);
            }
            return list.Count == 0 ? null : list;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void WriteInstalledList(string installDirectory, IEnumerable<string> relativePaths)
        => File.WriteAllLines(Path.Combine(installDirectory, InstalledListName),
            new[] { "# Pane が入れたファイルの一覧です。更新はここにあるファイルだけを入れ替えます。" }.Concat(relativePaths));

    /// <summary>展開した配布物のファイルを、相対パスの一覧にする。data フォルダは除く。</summary>
    public static List<string> Enumerate(string root)
        => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(IsSafeRelativePath)
            .Where(p => !string.Equals(p, InstalledListName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.Ordinal)
            .ToList();

    public static bool IsSafeRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains(':') || path.StartsWith('/') || path.StartsWith('\\')) return false;
        string[] parts = path.Split('/', '\\');
        // 末尾の "." や空白は Windows が落とすので、"data." が data を指してしまう
        if (parts.Any(p => p.Length == 0 || p.EndsWith('.') || p.EndsWith(' '))) return false;
        return !string.Equals(parts[0], DataFolderName, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(parts[0], FolderReplacer.BackupFolderName, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(path, FolderReplacer.MarkerName, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(path, FolderReplacer.StagedExeName, StringComparison.OrdinalIgnoreCase);
    }
}
