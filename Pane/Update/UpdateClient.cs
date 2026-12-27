using System.Security.Cryptography;

namespace Pane.Update;

internal enum UpdateCheckStatus
{
    UpToDate,
    Available,
    /// <summary>新しい版はあるが、照合値ファイルがまだそろっていない(GitHub の下書き公開直後など)。</summary>
    Preparing,
    Error,
}

internal sealed record UpdateCheck(UpdateCheckStatus Status, UpdateRelease? Release, string Message);

/// <summary>
/// 更新の確認とダウンロード。HttpClient は差し替えられる(テストは実際の確認先へつながない)。
/// </summary>
internal sealed class UpdateClient
{
    /// <summary>確認の待ち時間の上限。</summary>
    public TimeSpan CheckTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>ダウンロードでデータがこの時間届かなければ打ち切る(全体の時間では区切らない)。</summary>
    public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>配布物の大きさの上限(配布元の応答をそのまま信じて際限なく書き込まない)。</summary>
    private const long MaxDownloadBytes = 500L * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly Action<string> _log;

    public UpdateClient(HttpClient http, Action<string>? log = null)
    {
        _http = http;
        _log = log ?? (_ => { });
    }

    /// <summary>
    /// 新しい版があるかを調べる。例外は投げず、失敗は Error と理由にする。
    /// </summary>
    /// <param name="forRepair">配布物の修復。手元と同じ版も取り直す対象にする。</param>
    public async Task<UpdateCheck> CheckAsync(UpdateSource source, UpdateVersion current, bool forRepair = false, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(CheckTimeout);
        try
        {
            UpdateRelease? release;
            if (source.Kind == UpdateSourceKind.GitHub)
            {
                string xml = await GetStringAsync(source.AtomUrl, cts.Token) ?? throw new UpdateException("配布元にリリースの一覧がありません（404）。");
                var latest = UpdateFeedLogic.LatestFromAtom(xml);
                release = latest is { } l ? UpdateFeedLogic.ForGitHub(source, l.Tag, l.Version) : null;
            }
            else
            {
                string json;
                if (source.Kind == UpdateSourceKind.Folder)
                {
                    string path = Path.Combine(source.Location, UpdateSource.ManifestFileName);
                    // 切れた共有フォルダーは読み出しが戻らないことがあるので、裏で読んで時間で打ち切る
                    json = await Task.Run(() => File.ReadAllText(path)).WaitAsync(cts.Token);
                }
                else
                {
                    json = await GetStringAsync(source.Location, cts.Token) ?? throw new UpdateException("確認先に latest.json がありません（404）。");
                }
                release = UpdateFeedLogic.ForManifest(source, json);
            }

            bool offer = release is not null && (forRepair ? release.Version >= current : release.Version > current);
            if (!offer) return new UpdateCheck(UpdateCheckStatus.UpToDate, null, $"最新の版です（{current}）");

            if (release!.Sha256 is null)
            {
                string fileName = UpdateSource.AssetFileName(release.Version);
                string? text = await GetStringAsync(release.ChecksumLocation!, cts.Token);
                string? sha = text is null ? null : UpdateFeedLogic.ParseChecksum(text, fileName);
                if (sha is null)
                {
                    _log($"更新の確認: {release.Version} の照合値ファイルがまだ無い(または読めない)");
                    return new UpdateCheck(UpdateCheckStatus.Preparing, release,
                        $"新しい版 {release.Version} の配布物を準備しているところです。しばらくしてからもう一度確認してください。");
                }
                release = release with { Sha256 = sha };
            }
            return new UpdateCheck(UpdateCheckStatus.Available, release, $"新しい版 {release.Version} があります");
        }
        catch (Exception ex)
        {
            _log($"更新の確認に失敗: {ex}");
            return new UpdateCheck(UpdateCheckStatus.Error, null, Describe(ex));
        }
    }

    /// <summary>
    /// 配布物を <paramref name="destination"/> へ取ってきて、SHA256 を照合する。
    /// 一致しないときは書いたファイルを消して例外を投げる。
    /// </summary>
    public async Task DownloadAsync(UpdateSource source, UpdateRelease release, string destination, IProgress<int>? progress, CancellationToken ct = default)
    {
        if (release.Sha256 is null) throw new UpdateException("照合値（SHA256）が無いため、入れ替えません。");
        try
        {
            if (source.Kind == UpdateSourceKind.Folder)
            {
                // 開くところから戻らないことがある(切れた共有フォルダー)
                await using FileStream input = await Task.Run(() => new FileStream(
                    release.Download, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
                    .WaitAsync(StallTimeout, ct);
                await CopyWithStallTimeoutAsync(input, destination, input.Length, progress, ct);
            }
            else
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, release.Download);
                request.Headers.Accept.ParseAdd("application/octet-stream");
                using HttpResponseMessage response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                    .WaitAsync(StallTimeout, ct);
                _log($"更新のダウンロード: 応答 {(int)response.StatusCode}, Content-Type={response.Content.Headers.ContentType}, " +
                     $"Content-Length={response.Content.Headers.ContentLength}, 転送先={response.RequestMessage?.RequestUri?.Host}");
                response.EnsureSuccessStatusCode();
                if (response.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps)
                    throw new UpdateException("ダウンロードが https 以外へ転送されたため中止しました。");
                await using Stream input = await response.Content.ReadAsStreamAsync(ct);
                await CopyWithStallTimeoutAsync(input, destination, response.Content.Headers.ContentLength ?? 0, progress, ct);
            }

            string actual;
            await using (FileStream file = File.OpenRead(destination))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(file, ct)).ToLowerInvariant();
            if (!string.Equals(actual, release.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                _log($"更新の検証: SHA256が一致しない(期待={release.Sha256}, 実際={actual})");
                throw new UpdateException("ダウンロードしたファイルが壊れているか、配布元のものと一致しませんでした。");
            }
            _log("更新の検証: SHA256が一致した");
        }
        catch
        {
            try { File.Delete(destination); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    private async Task CopyWithStallTimeoutAsync(Stream input, string destination, long total, IProgress<int>? progress, CancellationToken ct)
    {
        await using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = new byte[81920];
        long received = 0;
        int lastPercent = -1;
        while (true)
        {
            int read = await input.ReadAsync(buffer, ct).AsTask().WaitAsync(StallTimeout, ct);
            if (read <= 0) break;
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
            received += read;
            if (received > MaxDownloadBytes) throw new UpdateException("配布物が大きすぎるため中止しました。");
            if (total <= 0 || progress is null) continue;
            int percent = (int)Math.Min(100, received * 100 / total);
            if (percent == lastPercent) continue;
            lastPercent = percent;
            progress.Report(percent);
        }
    }

    /// <summary>本文を返す。404 は null。</summary>
    private async Task<string?> GetStringAsync(string url, CancellationToken ct)
    {
        using HttpResponseMessage response = await _http.GetAsync(url, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri is { } final && final.Scheme != Uri.UriSchemeHttps)
            throw new UpdateException("https 以外へ転送されたため中止しました。");
        return await response.Content.ReadAsStringAsync(ct);
    }

    /// <summary>失敗の理由を、利用者に読める日本語にする(例外の英語の文言は出さない)。</summary>
    public static string Describe(Exception ex) => ex switch
    {
        UpdateException => ex.Message,
        OperationCanceledException or TimeoutException => "時間内に応答がありませんでした。",
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.ProxyAuthenticationRequired } => "プロキシの認証に失敗しました。",
        HttpRequestException { StatusCode: { } code } => $"配布元から {(int)code} が返りました。",
        HttpRequestException => "配布元へ接続できませんでした。ネットワークを確認してください。",
        FileNotFoundException or DirectoryNotFoundException => "確認先のフォルダに、必要なファイルがありません。",
        UnauthorizedAccessException => "ファイルを読み書きする権限がありません。",
        IOException => "ファイルの読み書きに失敗しました。",
        InvalidDataException => "配布物が壊れています。",
        _ => "原因の分からない失敗が起きました。ログを確認してください。",
    };
}
