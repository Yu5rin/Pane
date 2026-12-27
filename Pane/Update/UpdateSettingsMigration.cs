namespace Pane.Update;

/// <summary>
/// v1.6.1 までの更新の設定(updateCheckUrl / checkUpdateOnStartup)を、今の形へ引き継ぐ。
/// </summary>
internal static class UpdateSettingsMigration
{
    /// <param name="legacyUrl">旧版の updateCheckUrl。既定値(GitHub の API)か、利用者が書き換えた値。</param>
    /// <param name="checkOnStartup">旧版の「起動時に確認する」。</param>
    /// <returns>新しい確認先(空欄=GitHub)と、起動時に確認するか。</returns>
    public static (string Source, bool CheckOnStartup) Migrate(string? legacyUrl, bool checkOnStartup)
    {
        // 旧版は「空にすると更新の確認そのものを無効にできる」だった。通信を始めないよう、起動時の確認を切る
        if (legacyUrl is not null && legacyUrl.Trim().Length == 0) return ("", false);
        string url = legacyUrl?.Trim() ?? "";
        if (string.Equals(url, UpdateSource.LegacyDefaultCheckUrl, StringComparison.OrdinalIgnoreCase)) return ("", checkOnStartup);
        // 書き換えてあった値はそのまま引き継ぐ。使えない値(http など)は、確認のときに理由を出す
        return (url, checkOnStartup);
    }
}
