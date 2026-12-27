using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Pane.Update;

/// <summary>見つかった版。<see cref="Sha256"/> が null のときは <see cref="ChecksumLocation"/> を取りに行く。</summary>
internal sealed record UpdateRelease(
    UpdateVersion Version, string Download, string? Sha256, string? ChecksumLocation, string? Notes, string PageUrl);

/// <summary>releases.atom・照合値ファイル・latest.json の読み取り。通信には触れない。</summary>
internal static partial class UpdateFeedLogic
{
    /// <summary>
    /// releases.atom から、解釈できる正式版のうち最大のものを返す(無ければ null)。
    /// Atom でない応答(社内の認証ページなど)は「最新です」と取り違えないよう失敗にする。
    /// </summary>
    public static (string Tag, UpdateVersion Version)? LatestFromAtom(string xml)
    {
        XDocument doc;
        try { doc = XDocument.Parse(xml); }
        catch (System.Xml.XmlException ex)
        {
            throw new UpdateException("配布元の応答を読めませんでした（社内の認証ページなどに差し替わっている可能性があります）。", ex);
        }
        XNamespace atom = "http://www.w3.org/2005/Atom";
        if (doc.Root is null || doc.Root.Name != atom + "feed")
            throw new UpdateException("配布元の応答がリリースの一覧ではありません（社内の認証ページなどの可能性があります）。");

        (string, UpdateVersion)? best = null;
        foreach (XElement link in doc.Root.Elements(atom + "entry").Elements(atom + "link"))
        {
            Match m = TagInUrl().Match((string?)link.Attribute("href") ?? "");
            if (!m.Success) continue;
            string tag = Uri.UnescapeDataString(m.Groups[1].Value);
            if (UpdateVersion.TryParse(tag, out UpdateVersion v) && (best is null || v > best.Value.Item2)) best = (tag, v);
        }
        return best;
    }

    /// <summary>照合値ファイルから値を取り出す(「値」だけでも「値  ファイル名」でもよい)。無ければ null。</summary>
    public static string? ParseChecksum(string text, string expectedFileName)
    {
        foreach (string raw in text.Split('\n'))
        {
            // メモ帳などで保存すると先頭に BOM が付く。Trim では落ちないので明示的に落とす
            string line = raw.Trim().TrimStart('\uFEFF').Trim();
            Match m = Sha256Line().Match(line);
            if (!m.Success) continue;
            string name = m.Groups[2].Value.TrimStart('*').Trim();
            if (name.Length == 0 || string.Equals(name, expectedFileName, StringComparison.OrdinalIgnoreCase))
                return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    public static UpdateRelease ForGitHub(UpdateSource source, string tag, UpdateVersion version)
    {
        string url = source.GitHubAssetUrl(tag, version);
        return new UpdateRelease(version, url, null, url + ".sha256", null, source.ReleasePageUrl(tag));
    }

    /// <summary>
    /// latest.json を読む。形式は { "version", "file", "sha256", "notes" }。
    /// file は latest.json と同じ場所のファイル名だけを受け付ける(確認先を書き換えられたときに、
    /// よその配布物を入れられないようにするため)。
    /// </summary>
    public static UpdateRelease ForManifest(UpdateSource source, string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json.TrimStart('\uFEFF')); }
        catch (JsonException ex) { throw new UpdateException("latest.json の中身を読めません。", ex); }
        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new UpdateException("latest.json の中身が { … } ではありません。");
            string? Text(string name) =>
                root.TryGetProperty(name, out JsonElement p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

            if (!UpdateVersion.TryParse(Text("version"), out UpdateVersion version))
                throw new UpdateException("latest.json の version を版として読めません。");

            string file = Text("file") ?? UpdateSource.AssetFileName(version);
            if (file.Length == 0 || file.IndexOfAny(['/', '\\', ':']) >= 0 || file.Contains("..", StringComparison.Ordinal))
                throw new UpdateException("latest.json の file には、同じ場所にあるファイルの名前だけを書いてください。");

            string? sha = Text("sha256")?.Trim().ToLowerInvariant();
            if (sha is null || !Sha256Hex().IsMatch(sha))
                throw new UpdateException("latest.json に正しい sha256（64 桁の 16 進）がありません。");

            string download = source.Kind == UpdateSourceKind.Folder
                ? Path.Combine(source.Location, file)
                : new Uri(new Uri(source.Location), Uri.EscapeDataString(file)).AbsoluteUri;
            return new UpdateRelease(version, download, sha, null, Text("notes"), source.HomeUrl);
        }
    }

    [GeneratedRegex(@"/releases/tag/([^/?#]+)")]
    private static partial Regex TagInUrl();

    [GeneratedRegex(@"^([0-9a-fA-F]{64})(?:\s+(.*))?$")]
    private static partial Regex Sha256Line();

    [GeneratedRegex(@"^[0-9a-f]{64}$")]
    private static partial Regex Sha256Hex();
}
