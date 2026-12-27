using System.Text.Json;

namespace Pane.Update;

/// <summary>
/// 管理者が exe の横に置く設定ファイル(Pane.update.json)。会社でまとめて配るときに、確認先を
/// 社内の共有フォルダなどに固定するために使う。ここで決めた項目は、利用者の設定より優先する。
/// 例: { "source": "\\\\fileserver\\tools\\Pane", "checkOnStartup": true, "disabled": false }
/// </summary>
internal sealed record UpdatePolicy(string? Source, bool? CheckOnStartup, bool Disabled, bool Broken)
{
    public const string FileName = "Pane.update.json";

    public static UpdatePolicy? Load(string exeDirectory)
    {
        string path = Path.Combine(exeDirectory, FileName);
        // 壊れていたら更新を止める(意図しない確認先へ行かないよう、安全側に倒す)
        var broken = new UpdatePolicy(null, false, true, true);
        try
        {
            if (!File.Exists(path)) return null;
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path),
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            JsonElement r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) return broken;

            string? source = null;
            bool? check = null;
            bool disabled = false;
            foreach (JsonProperty p in r.EnumerateObject())
            {
                switch (p.Name)
                {
                    case "source" when p.Value.ValueKind == JsonValueKind.String: source = p.Value.GetString(); break;
                    case "checkOnStartup" when p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False: check = p.Value.GetBoolean(); break;
                    case "disabled" when p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False: disabled = p.Value.GetBoolean(); break;
                    // 値の型を書き違えたもの(\"disabled\": \"true\" など)を黙って無視すると、止めたつもりで止まらない
                    case "source" or "checkOnStartup" or "disabled": return broken;
                }
            }
            return new UpdatePolicy(source, check, disabled, false);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return broken;
        }
    }
}
