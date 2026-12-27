namespace Pane.Update;

internal enum UpdateSourceKind
{
    /// <summary>GitHub のリリース(既定)。releases.atom で確認し、配布物の URL は規則で組み立てる。</summary>
    GitHub,
    /// <summary>Web サーバーに置いた latest.json(https)。</summary>
    Manifest,
    /// <summary>共有フォルダやローカルのフォルダ(latest.json と配布物を置く)。</summary>
    Folder,
}

/// <summary>
/// 更新の確認先。設定の文字列から決める。
///   空 → GitHub(既定) / https:// → latest.json の URL(末尾が .json でなければ latest.json を補う) /
///   それ以外(\\server\share\Pane、C:\Pane\updates など) → フォルダ(完全なパスだけ)。http と相対パスは断る。
/// </summary>
internal sealed record UpdateSource(UpdateSourceKind Kind, string Location)
{
    public const string DefaultRepositoryUrl = "https://github.com/Yu5rin/pane";
    public const string ManifestFileName = "latest.json";

    /// <summary>v1.6.1 までの既定値(updateCheckUrl)。これが入っていれば「空欄」と同じに扱う。</summary>
    public const string LegacyDefaultCheckUrl = "https://api.github.com/repos/Yu5rin/pane/releases/latest";

    public static UpdateSource Default { get; } = new(UpdateSourceKind.GitHub, DefaultRepositoryUrl);

    /// <summary>配布物の名前。旧版(v1.6.1 まで)も同じ名前を当てにしているので変えない。</summary>
    public static string AssetFileName(UpdateVersion version) => $"Pane-v{version}-win-x64.zip";

    public string AtomUrl => $"{Location}/releases.atom";

    public string ReleasePageUrl(string tag) => $"{Location}/releases/tag/{Uri.EscapeDataString(tag)}";

    public string GitHubAssetUrl(string tag, UpdateVersion version) =>
        $"{Location}/releases/download/{Uri.EscapeDataString(tag)}/{AssetFileName(version)}";

    /// <summary>「配布元を開く」で開く場所。</summary>
    public string HomeUrl => Kind switch
    {
        UpdateSourceKind.GitHub => $"{Location}/releases/latest",
        UpdateSourceKind.Folder => Location,
        _ => new Uri(new Uri(Location), ".").AbsoluteUri,
    };

    /// <summary>確認先の文字列を解釈する。使えないときは、画面に出せる日本語の理由を持った例外を投げる。</summary>
    public static UpdateSource Parse(string? text)
    {
        string s = text?.Trim() ?? "";
        if (s.Length == 0 || string.Equals(s, LegacyDefaultCheckUrl, StringComparison.OrdinalIgnoreCase)) return Default;

        // 「://」を含むものは URL として扱い、https 以外は断る(file:// などをフォルダ扱いしないため)
        if (s.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(s, UriKind.Absolute, out Uri? uri))
                throw new UpdateException($"更新の確認先の URL を読めません：{s}");
            if (uri.Scheme == Uri.UriSchemeHttp)
                throw new UpdateException("更新の確認先には https の URL を指定してください（http は途中で書き換えられるおそれがあるため使えません）。");
            if (uri.Scheme != Uri.UriSchemeHttps)
                throw new UpdateException($"更新の確認先に使える URL は https だけです：{s}");

            string[] segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) && segments.Length >= 2)
                return new UpdateSource(UpdateSourceKind.GitHub, $"https://github.com/{segments[0]}/{segments[1]}");
            // 旧版の設定に書けた API の URL も、同じリポジトリとして読む
            if (string.Equals(uri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase)
                && segments.Length >= 3 && segments[0] == "repos")
                return new UpdateSource(UpdateSourceKind.GitHub, $"https://github.com/{segments[1]}/{segments[2]}");

            // .json かどうかはパスの部分だけで判断する(?token=… が付いていても見誤らないように)
            if (uri.AbsolutePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                return new UpdateSource(UpdateSourceKind.Manifest, uri.AbsoluteUri);

            var builder = new UriBuilder(uri) { Path = uri.AbsolutePath.TrimEnd('/') + "/" + ManifestFileName };
            return new UpdateSource(UpdateSourceKind.Manifest, builder.Uri.AbsoluteUri);
        }

        if (!IsFullyQualifiedFolder(s))
            throw new UpdateException("更新の確認先のフォルダは、完全なパス（C:\\… や \\\\サーバー\\共有）で指定してください。");
        return new UpdateSource(UpdateSourceKind.Folder, s);
    }

    /// <summary>
    /// ドライブ付き(C:\)か UNC(\\server\share)だけを完全なパスとみなす。テストを Linux で回すため、
    /// Windows 以外では "/" 始まりも受け付ける。
    /// </summary>
    private static bool IsFullyQualifiedFolder(string s)
        => (s.Length >= 3 && char.IsAsciiLetter(s[0]) && s[1] == ':' && s[2] is '\\' or '/')
        || (s.StartsWith(@"\\", StringComparison.Ordinal) && s.Length > 2)
        || (!OperatingSystem.IsWindows() && s.StartsWith('/'));
}
