using System.Net;
using System.Security.Cryptography;
using System.Text;
using Pane.Update;

namespace Pane.Tests;

/// <summary>更新(仕様書 第4.1a節)の判断と入れ替え。通信は差し替え、実際の確認先へはつながない。</summary>
public sealed class UpdateTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("pane-update-test-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static UpdateVersion V(string text)
    {
        Assert.True(UpdateVersion.TryParse(text, out UpdateVersion v), text);
        return v;
    }

    // ---- 版 ----

    [Theory]
    [InlineData("1.10.0", "1.9.0")]
    [InlineData("v2.0.0", "1.99.99")]
    public void 版は数値で比べる(string newer, string older) => Assert.True(V(newer) > V(older));

    [Theory]
    [InlineData("1.2.3.0", "1.2.3")]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3+abc123", "1.2.3")]
    public void 四桁目と接頭辞と追記は無視する(string a, string b) => Assert.Equal(0, V(a).CompareTo(V(b)));

    [Theory]
    [InlineData("1.2.3-beta")]
    [InlineData("nightly")]
    [InlineData("")]
    public void 正式版でないものは解釈しない(string text) => Assert.False(UpdateVersion.TryParse(text, out _));

    // ---- 確認先 ----

    [Theory]
    [InlineData("")]
    [InlineData("https://api.github.com/repos/Yu5rin/pane/releases/latest")]
    [InlineData("https://github.com/Yu5rin/pane")]
    public void 空欄と旧版の既定値はGitHubのリリース(string text)
    {
        UpdateSource s = UpdateSource.Parse(text);
        Assert.Equal(UpdateSourceKind.GitHub, s.Kind);
        Assert.Equal("https://github.com/Yu5rin/pane/releases.atom", s.AtomUrl);
    }

    [Fact]
    public void 配布物と照合値のURLは規則で組み立てる()
    {
        UpdateRelease r = UpdateFeedLogic.ForGitHub(UpdateSource.Default, "v1.7.0", V("1.7.0"));
        // 名前は旧版(v1.6.1 まで)も当てにしている
        Assert.Equal("https://github.com/Yu5rin/pane/releases/download/v1.7.0/Pane-v1.7.0-win-x64.zip", r.Download);
        Assert.Equal(r.Download + ".sha256", r.ChecksumLocation);
    }

    [Theory]
    [InlineData("https://intra.example.com/pane", "https://intra.example.com/pane/latest.json")]
    [InlineData("https://intra.example.com/x/latest.json?token=a", "https://intra.example.com/x/latest.json?token=a")]
    public void httpsはlatestJsonを読む(string text, string expected)
    {
        UpdateSource s = UpdateSource.Parse(text);
        Assert.Equal(UpdateSourceKind.Manifest, s.Kind);
        Assert.Equal(expected, s.Location);
    }

    [Theory]
    [InlineData("http://intra.example.com/pane")]
    [InlineData("ftp://example.com/")]
    [InlineData("file:///C:/x")]
    [InlineData("updates")]
    [InlineData(@"..\updates")]
    [InlineData(@"C:updates")]
    public void httpと相対パスは断る(string text) => Assert.Throws<UpdateException>(() => UpdateSource.Parse(text));

    [Theory]
    [InlineData(@"C:\Pane\updates")]
    [InlineData(@"\\server\share\Pane")]
    public void 共有フォルダは完全なパスだけ(string text) => Assert.Equal(UpdateSourceKind.Folder, UpdateSource.Parse(text).Kind);

    // ---- releases.atom・照合値・latest.json ----

    private static string Atom(params string[] tags) =>
        "<?xml version=\"1.0\"?><feed xmlns=\"http://www.w3.org/2005/Atom\">" +
        string.Concat(tags.Select(t => $"<entry><link rel=\"alternate\" href=\"https://github.com/o/r/releases/tag/{t}\"/></entry>")) +
        "</feed>";

    [Fact]
    public void Atomは正式版の最大を選ぶ()
        => Assert.Equal("v1.10.0", UpdateFeedLogic.LatestFromAtom(Atom("v1.9.0", "v1.10.0", "v2.0.0-beta", "old"))!.Value.Tag);

    [Theory]
    [InlineData("<html><body>サインインしてください</body></html>")]
    [InlineData("認証が必要です")]
    public void Atomでない応答は最新ですにせず失敗にする(string body)
        => Assert.Throws<UpdateException>(() => UpdateFeedLogic.LatestFromAtom(body));

    [Fact]
    public void 照合値ファイルを読む()
    {
        string sha = new('a', 64);
        Assert.Equal(sha, UpdateFeedLogic.ParseChecksum($"{sha}  Pane-v1.7.0-win-x64.zip\n", "Pane-v1.7.0-win-x64.zip"));
        Assert.Equal(sha, UpdateFeedLogic.ParseChecksum("\uFEFF" + sha.ToUpperInvariant(), "x.zip"));
        Assert.Null(UpdateFeedLogic.ParseChecksum($"{sha}  other.zip", "Pane-v1.7.0-win-x64.zip"));
        Assert.Null(UpdateFeedLogic.ParseChecksum("<html></html>", "x.zip"));
    }

    [Theory]
    [InlineData(@"""../x.zip""")]
    [InlineData(@"""https://evil.example/x.zip""")]
    [InlineData(@"""a\\b.zip""")]
    public void latestJsonのfileは同じ場所の名前だけ(string file)
    {
        string json = $"{{\"version\":\"1.7.0\",\"file\":{file},\"sha256\":\"{new string('a', 64)}\"}}";
        Assert.Throws<UpdateException>(() => UpdateFeedLogic.ForManifest(UpdateSource.Parse("https://example.com/p/"), json));
    }

    [Fact]
    public void latestJsonはsha256が要る()
        => Assert.Throws<UpdateException>(() => UpdateFeedLogic.ForManifest(
            UpdateSource.Parse("https://example.com/p/"), "{\"version\":\"1.7.0\",\"file\":\"a.zip\"}"));

    // ---- 管理者の設定 ----

    [Fact]
    public void 管理者の設定を読む()
    {
        File.WriteAllText(Path.Combine(_root, UpdatePolicy.FileName),
            "{ // 社内\n \"source\": \"\\\\\\\\fs\\\\Pane\", \"checkOnStartup\": false, }");
        UpdatePolicy p = UpdatePolicy.Load(_root)!;
        Assert.Equal(@"\\fs\Pane", p.Source);
        Assert.False(p.CheckOnStartup);
        Assert.False(p.Disabled);
    }

    [Theory]
    [InlineData("{ 壊れている")]
    [InlineData("[]")]
    [InlineData("{ \"disabled\": \"true\" }")]
    public void 壊れた管理者の設定は更新を止める(string content)
    {
        File.WriteAllText(Path.Combine(_root, UpdatePolicy.FileName), content);
        Assert.True(UpdatePolicy.Load(_root)!.Disabled);
    }

    [Fact]
    public void 管理者の設定が無ければnull() => Assert.Null(UpdatePolicy.Load(_root));

    // ---- 旧版の設定の引き継ぎ ----

    [Theory]
    [InlineData("https://api.github.com/repos/Yu5rin/pane/releases/latest", true, "", true)]
    [InlineData("https://api.github.com/repos/Yu5rin/pane/releases/latest", false, "", false)]
    [InlineData("", true, "", false)] // 旧版は空欄で「確認しない」だった
    [InlineData("https://intra.example.com/latest.json", true, "https://intra.example.com/latest.json", true)]
    public void 旧版の設定を引き継ぐ(string url, bool check, string source, bool expectedCheck)
        => Assert.Equal((source, expectedCheck), UpdateSettingsMigration.Migrate(url, check));

    // ---- 確認とダウンロード ----

    private sealed class FakeHandler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Requested { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested.Add(request.RequestUri!.AbsoluteUri);
            HttpResponseMessage response = respond(request.RequestUri.AbsoluteUri);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    private static HttpResponseMessage Status(HttpStatusCode code) => new(code);

    [Fact]
    public async Task 照合値がそろうまでは準備中()
    {
        var handler = new FakeHandler(url => url.EndsWith(".atom") ? Ok(Atom("v1.7.0")) : Status(HttpStatusCode.NotFound));
        UpdateCheck r = await new UpdateClient(new HttpClient(handler)).CheckAsync(UpdateSource.Default, V("1.6.1"));
        Assert.Equal(UpdateCheckStatus.Preparing, r.Status);
        Assert.Contains("準備しているところ", r.Message);
    }

    [Fact]
    public async Task 新しい版があれば照合値まで取る()
    {
        string sha = new('b', 64);
        var handler = new FakeHandler(url => url.EndsWith(".atom") ? Ok(Atom("v1.7.0")) : Ok($"{sha}  Pane-v1.7.0-win-x64.zip"));
        UpdateCheck r = await new UpdateClient(new HttpClient(handler)).CheckAsync(UpdateSource.Default, V("1.6.1"));
        Assert.Equal(UpdateCheckStatus.Available, r.Status);
        Assert.Equal(sha, r.Release!.Sha256);
    }

    [Theory]
    [InlineData("1.7.0")]
    [InlineData("1.8.0")]
    public async Task 同じ版や古い版は入れない(string current)
    {
        var handler = new FakeHandler(_ => Ok(Atom("v1.7.0")));
        UpdateCheck r = await new UpdateClient(new HttpClient(handler)).CheckAsync(UpdateSource.Default, V(current));
        Assert.Equal(UpdateCheckStatus.UpToDate, r.Status);
        Assert.Single(handler.Requested);
    }

    [Fact]
    public async Task 通信の失敗は理由つきのエラー()
    {
        var handler = new FakeHandler(_ => Status(HttpStatusCode.Forbidden));
        UpdateCheck r = await new UpdateClient(new HttpClient(handler)).CheckAsync(UpdateSource.Default, V("1.0.0"));
        Assert.Equal(UpdateCheckStatus.Error, r.Status);
        Assert.Contains("403", r.Message);
    }

    private (string Folder, string Sha) MakeFolderSource(string version, string? shaOverride = null)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "source")).FullName;
        byte[] zip = Encoding.UTF8.GetBytes("zip-" + version);
        File.WriteAllBytes(Path.Combine(folder, $"Pane-v{version}-win-x64.zip"), zip);
        string sha = shaOverride ?? Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant();
        File.WriteAllText(Path.Combine(folder, "latest.json"),
            $"{{\"version\":\"{version}\",\"file\":\"Pane-v{version}-win-x64.zip\",\"sha256\":\"{sha}\",\"notes\":\"直した\"}}");
        return (folder, sha);
    }

    [Fact]
    public async Task 共有フォルダから確認して写して照合する()
    {
        (string folder, _) = MakeFolderSource("1.7.0");
        UpdateSource source = UpdateSource.Parse(folder);
        var client = new UpdateClient(new HttpClient(new FakeHandler(_ => throw new InvalidOperationException("通信しない"))));
        UpdateCheck r = await client.CheckAsync(source, V("1.6.1"));
        Assert.Equal(UpdateCheckStatus.Available, r.Status);
        Assert.Equal("直した", r.Release!.Notes);
        string destination = Path.Combine(_root, "downloaded.zip");
        await client.DownloadAsync(source, r.Release, destination, null);
        Assert.Equal("zip-1.7.0", File.ReadAllText(destination));
    }

    [Fact]
    public async Task 照合値が合わなければ残さない()
    {
        (string folder, _) = MakeFolderSource("1.7.0", new string('0', 64));
        UpdateSource source = UpdateSource.Parse(folder);
        var client = new UpdateClient(new HttpClient(new FakeHandler(_ => Status(HttpStatusCode.NotFound))));
        UpdateCheck r = await client.CheckAsync(source, V("1.6.1"));
        string destination = Path.Combine(_root, "downloaded.zip");
        await Assert.ThrowsAsync<UpdateException>(() => client.DownloadAsync(source, r.Release!, destination, null));
        Assert.False(File.Exists(destination));
    }

    private sealed class StallingStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            return 0;
        }
    }

    [Fact]
    public async Task データが届かなければ打ち切る()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StallingStream()) });
        var client = new UpdateClient(new HttpClient(handler)) { StallTimeout = TimeSpan.FromMilliseconds(100) };
        var release = new UpdateRelease(V("1.7.0"), "https://example.com/a.zip", new string('a', 64), null, null, "");
        await Assert.ThrowsAsync<TimeoutException>(() =>
            client.DownloadAsync(UpdateSource.Default, release, Path.Combine(_root, "x.zip"), null));
    }

    // ---- 入れ替え ----

    private static void Write(string root, string relative, string content)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static Dictionary<string, string> Snapshot(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText);

    private (string Install, string New) MakeInstall()
    {
        string install = Directory.CreateDirectory(Path.Combine(_root, "install")).FullName;
        string next = Directory.CreateDirectory(Path.Combine(_root, "new")).FullName;
        Write(install, "Pane.exe", "old-exe");
        Write(install, "dist/index.html", "old-html");
        Write(install, "dist/old-chunk.js", "old-chunk");
        PackageFiles.WriteInstalledList(install, new[] { "Pane.exe", "dist/index.html", "dist/old-chunk.js" });
        Write(install, "data/settings.json", "my-settings");
        Write(install, "dist/my-note.txt", "利用者が足したファイル");
        Write(install, "memo.md", "利用者のメモ");
        Write(next, "Pane.exe", "new-exe");
        Write(next, "dist/index.html", "new-html");
        Write(next, "dist/new-chunk.js", "new-chunk");
        return (install, next);
    }

    [Fact]
    public void 入れ替えは利用者のファイルを残し退避と目印を消す()
    {
        (string install, string next) = MakeInstall();
        FolderReplacer.Replace(install, next);

        Dictionary<string, string> after = Snapshot(install);
        Assert.Equal("new-exe", after["Pane.exe"]);
        Assert.Equal("new-html", after["dist/index.html"]);
        Assert.True(after.ContainsKey("dist/new-chunk.js"));
        Assert.False(after.ContainsKey("dist/old-chunk.js"));
        Assert.Equal("my-settings", after["data/settings.json"]);
        Assert.Equal("利用者が足したファイル", after["dist/my-note.txt"]);
        Assert.Equal("利用者のメモ", after["memo.md"]);
        Assert.False(File.Exists(Path.Combine(install, FolderReplacer.MarkerName)));
        Assert.False(Directory.Exists(Path.Combine(install, FolderReplacer.BackupFolderName)));
        Assert.Equal(new[] { "Pane.exe", "dist/index.html", "dist/new-chunk.js" }, PackageFiles.ReadInstalledList(install));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void 途中で失敗したら全部戻す(int failAt)
    {
        (string install, string next) = MakeInstall();
        Dictionary<string, string> before = Snapshot(install);
        int count = 0;
        Assert.Throws<IOException>(() => FolderReplacer.Replace(install, next, (from, to) =>
        {
            if (++count == failAt)
            {
                File.WriteAllText(to, "書きかけ");
                throw new IOException("失敗させる");
            }
            File.Copy(from, to);
        }));
        Assert.Equal(before, Snapshot(install));
    }

    [Fact]
    public void 一覧が無ければ入れ替えない()
    {
        (string install, string next) = MakeInstall();
        File.Delete(Path.Combine(install, PackageFiles.InstalledListName));
        Dictionary<string, string> before = Snapshot(install);
        Assert.Throws<UpdateException>(() => FolderReplacer.Replace(install, next));
        Assert.Equal(before, Snapshot(install));
    }

    [Fact]
    public void 目印が残っていれば退避を消さない()
    {
        (string install, string next) = MakeInstall();
        Write(install, FolderReplacer.MarkerName, "updating");
        Write(install, FolderReplacer.BackupFolderName + "/Pane.exe", "退避した旧版");
        FolderReplacer.CleanupLeftovers(install);
        Assert.Throws<UpdateException>(() => FolderReplacer.Replace(install, next));
        Assert.True(File.Exists(Path.Combine(install, FolderReplacer.BackupFolderName, "Pane.exe")));
    }

    [Fact]
    public void 完了した目印は残っていても止めない()
    {
        (string install, _) = MakeInstall();
        Write(install, FolderReplacer.MarkerName, "completed");
        Write(install, FolderReplacer.BackupFolderName + "/Pane.exe", "古い");
        Assert.False(FolderReplacer.IsInterrupted(install));
        FolderReplacer.CleanupLeftovers(install);
        Assert.False(Directory.Exists(Path.Combine(install, FolderReplacer.BackupFolderName)));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("data/settings.json")]
    [InlineData("DATA./settings.json")]
    [InlineData("C:/x")]
    [InlineData("/x")]
    [InlineData(".update-backup/x")]
    public void 一覧の危ない名前は受け付けない(string name) => Assert.False(PackageFiles.IsSafeRelativePath(name));

    [Fact]
    public void 一覧に無い利用者のファイルと重なっても残す()
    {
        (string install, string next) = MakeInstall();
        Write(install, "dist/new-chunk.js", "利用者が置いた");
        FolderReplacer.Replace(install, next);
        Assert.Equal("new-chunk", File.ReadAllText(Path.Combine(install, "dist", "new-chunk.js")));
        Assert.Equal("利用者が置いた", File.ReadAllText(Path.Combine(install, "dist", "new-chunk.js" + FolderReplacer.UserBackupSuffix)));
    }

    [Fact]
    public void exeは最後に差し替えるので_写している間は旧版が残る()
    {
        (string install, string next) = MakeInstall();
        FolderReplacer.Replace(install, next, (from, to) =>
        {
            Assert.Equal("old-exe", File.ReadAllText(Path.Combine(install, "Pane.exe")));
            File.Copy(from, to);
        });
        Assert.False(File.Exists(Path.Combine(install, FolderReplacer.StagedExeName)));
    }

    [Fact]
    public void 途中で止まった入れ替えは退避から戻す()
    {
        (string install, _) = MakeInstall();
        Dictionary<string, string> before = Snapshot(install);
        // dist を退避して新しい版を写している途中で電源が落ちた状態
        Write(install, FolderReplacer.MarkerName, "updating");
        Write(install, FolderReplacer.StagedExeName, "new-exe");
        Write(install, FolderReplacer.BackupFolderName + "/dist/index.html", "old-html");
        Write(install, "dist/index.html", "書きかけ");
        Assert.True(FolderReplacer.TryRecover(install));
        Assert.Equal(before, Snapshot(install));
    }

    [Fact]
    public void exeを差し替えた後で止まっていれば戻さない()
    {
        (string install, _) = MakeInstall();
        Write(install, FolderReplacer.MarkerName, "updating");
        Write(install, FolderReplacer.BackupFolderName + "/Pane.exe", "退避した旧版");
        Assert.True(FolderReplacer.TryRecover(install));
        Assert.Equal("old-exe", File.ReadAllText(Path.Combine(install, "Pane.exe")));
        Assert.False(FolderReplacer.IsInterrupted(install));
    }

    [Fact]
    public void 写しかけの新版は戻すときに消す()
    {
        (string install, _) = MakeInstall();
        Dictionary<string, string> before = Snapshot(install);
        Write(install, FolderReplacer.MarkerName, "updating");
        Write(install, FolderReplacer.StagedExeName, "new-exe");
        Write(install, FolderReplacer.BackupFolderName + "/.incoming", "dist/index.html\ndist/new-chunk.js");
        File.Move(Path.Combine(install, "dist", "index.html"), Path.Combine(install, FolderReplacer.BackupFolderName, "index.tmp"));
        Directory.CreateDirectory(Path.Combine(install, FolderReplacer.BackupFolderName, "dist"));
        File.Move(Path.Combine(install, FolderReplacer.BackupFolderName, "index.tmp"),
            Path.Combine(install, FolderReplacer.BackupFolderName, "dist", "index.html"));
        Write(install, "dist/new-chunk.js", "写しかけ");
        Assert.True(FolderReplacer.TryRecover(install));
        Assert.Equal(before, Snapshot(install));
    }

    [Fact]
    public void 差し替え後に止まっても利用者の同名ファイルは残す()
    {
        (string install, _) = MakeInstall();
        Write(install, FolderReplacer.MarkerName, "updating");
        Write(install, FolderReplacer.BackupFolderName + "/Pane.exe", "旧版");
        Write(install, FolderReplacer.BackupFolderName + "/" + PackageFiles.InstalledListName, "Pane.exe\ndist/index.html");
        Write(install, FolderReplacer.BackupFolderName + "/dist/new-chunk.js", "利用者が置いた");
        Assert.True(FolderReplacer.TryRecover(install));
        Assert.Equal("利用者が置いた", File.ReadAllText(Path.Combine(install, "dist", "new-chunk.js" + FolderReplacer.UserBackupSuffix)));
    }

    [Fact]
    public void 退避が無ければ戻そうとしない()
    {
        (string install, _) = MakeInstall();
        Write(install, FolderReplacer.MarkerName, "updating");
        Assert.False(FolderReplacer.TryRecover(install));
        Assert.True(FolderReplacer.IsInterrupted(install));
    }

    [Fact]
    public void 読み取り専用の退避が残っていても次の入れ替えはできる()
    {
        (string install, string next) = MakeInstall();
        Write(install, FolderReplacer.BackupFolderName + "/x", "残り");
        File.SetAttributes(Path.Combine(install, FolderReplacer.BackupFolderName, "x"), FileAttributes.ReadOnly);
        FolderReplacer.Replace(install, next);
        Assert.False(Directory.Exists(Path.Combine(install, FolderReplacer.BackupFolderName)));
    }

    // ---- 「今すぐ更新」の順序 ----

    private sealed class FakeSteps : IUpdateInstallSteps
    {
        public List<string> Calls = new();
        public bool ConfirmAnswer = true;          // false = 「キャンセル」
        public bool EditedWhileDownloading;
        public string? LaunchFailure;
        public string? Cannot;
        public string? Busy;
        public Exception? DownloadError;
        private long _revision;

        public string? CannotInstallReason() => Cannot;
        public string? BusyReason() => Busy;
        public Task<UpdateCheck> CheckAsync() => Task.FromResult(new UpdateCheck(UpdateCheckStatus.Available,
            new UpdateRelease(V("1.7.0"), "x", new string('a', 64), null, null, ""), ""));
        public Task<bool> ConfirmUnsavedAndLockAsync() { Calls.Add("confirm"); return Task.FromResult(ConfirmAnswer); }
        public Task<IReadOnlyDictionary<object, long>> CaptureEditRevisionsAsync()
            => Task.FromResult<IReadOnlyDictionary<object, long>>(new Dictionary<object, long> { ["w"] = _revision });

        public Task<PreparedUpdate> PrepareAsync(UpdateRelease release)
        {
            Calls.Add("download");
            if (DownloadError is not null) throw DownloadError;
            if (EditedWhileDownloading) _revision++;
            return Task.FromResult(new PreparedUpdate(release.Version, "work", "new"));
        }

        public Task<string?> LaunchApplierAsync(PreparedUpdate prepared) { Calls.Add("launch"); return Task.FromResult(LaunchFailure); }
        public void Commit() => Calls.Add("commit");
        public void Discard(PreparedUpdate prepared) => Calls.Add("discard");
        public void Unlock() => Calls.Add("unlock");
    }

    [Fact]
    public async Task 保存の確認はダウンロードの前で_キャンセルなら何もしない()
    {
        var steps = new FakeSteps { ConfirmAnswer = false };
        UpdateInstallResult r = await UpdateInstallFlow.RunAsync(steps);
        Assert.False(r.Exiting);
        Assert.Null(r.NoticeKind);
        Assert.Equal(new[] { "confirm", "unlock" }, steps.Calls);
    }

    [Fact]
    public async Task 保存しないで進んでも_自動保存を捨てるのは引き受けられた後()
    {
        var steps = new FakeSteps();
        Assert.True((await UpdateInstallFlow.RunAsync(steps)).Exiting);
        Assert.Equal(new[] { "confirm", "download", "launch", "commit" }, steps.Calls);
    }

    [Fact]
    public async Task 引き受けられなければ何も捨てない()
    {
        var steps = new FakeSteps { LaunchFailure = "別の更新が進んでいます" };
        UpdateInstallResult r = await UpdateInstallFlow.RunAsync(steps);
        Assert.False(r.Exiting);
        Assert.Contains("別の更新", r.Text);
        Assert.Equal(new[] { "confirm", "download", "launch", "unlock", "discard" }, steps.Calls);
    }

    [Fact]
    public async Task ダウンロードの間の編集は中止する()
    {
        var steps = new FakeSteps { EditedWhileDownloading = true };
        UpdateInstallResult r = await UpdateInstallFlow.RunAsync(steps);
        Assert.Contains("編集があった", r.Text);
        Assert.DoesNotContain("launch", steps.Calls);
        Assert.Contains("discard", steps.Calls);
    }

    [Fact]
    public async Task ダウンロードに失敗すれば元に戻す()
    {
        var steps = new FakeSteps { DownloadError = new UpdateException("照合値が一致しません") };
        UpdateInstallResult r = await UpdateInstallFlow.RunAsync(steps);
        Assert.Contains("照合値", r.Text);
        Assert.Equal(new[] { "confirm", "download", "unlock" }, steps.Calls);
    }

    [Theory]
    [InlineData("出力しています", null)]
    [InlineData(null, "書き込めません")]
    public async Task 終了できない処理や入れ替えられない理由があれば始めない(string? busy, string? cannot)
    {
        var steps = new FakeSteps { Busy = busy, Cannot = cannot };
        Assert.Equal("error", (await UpdateInstallFlow.RunAsync(steps)).NoticeKind);
        Assert.Equal(new[] { "unlock" }, steps.Calls);
    }

    // ---- 適用する役 ----

    private sealed class FakeHost : IUpdateApplierHost
    {
        public bool LockFree = true;
        public bool OldExits = true;
        public List<string> Others = new();
        public List<(string Exe, IReadOnlyList<string> Args, bool Locked)> Started = new();
        public List<string> Notified = new();
        public bool Signaled;
        private bool _locked;

        private sealed class Held(Action release) : IDisposable { public void Dispose() => release(); }

        public IDisposable? TryAcquireLock(string installDirectory)
        {
            if (!LockFree) return null;
            _locked = true;
            return new Held(() => _locked = false);
        }

        public void SignalReady(string eventName) => Signaled = true;
        public bool WaitForExit(int processId, TimeSpan timeout) => OldExits;
        public IReadOnlyList<string> ProcessesRunningFrom(string directory) => Others;
        public void Start(string exePath, IReadOnlyList<string> arguments) => Started.Add((exePath, arguments, _locked));
        public void Notify(string message) => Notified.Add(message);
        public void Sleep(TimeSpan duration) { }
        public void Log(string message) { }
    }

    private UpdateApplierArgs Args(string install) => new(
        install, 123, UpdateApplierArgs.ReadyEventPrefix + "x", "", Path.Combine(_root, "result.txt"),
        "1.6.1", "1.7.0", new[] { "--stay-resident" });

    [Fact]
    public void 適用する役は入れ替えて錠を手放してから新版を起動する()
    {
        (string install, string next) = MakeInstall();
        var host = new FakeHost();
        Assert.Equal(0, UpdateApplier.Run(Args(install), next, host));
        Assert.True(host.Signaled);
        var started = Assert.Single(host.Started);
        Assert.Equal(new[] { "--updated-from", "1.6.1", "--stay-resident" }, started.Args);
        Assert.False(started.Locked);
        Assert.Equal("new-exe", File.ReadAllText(Path.Combine(install, "Pane.exe")));
        Assert.Empty(host.Notified);
    }

    [Fact]
    public void 錠が取れなければ合図を出さず理由を残す()
    {
        (string install, string next) = MakeInstall();
        var host = new FakeHost { LockFree = false };
        Assert.Equal(2, UpdateApplier.Run(Args(install), next, host));
        Assert.False(host.Signaled);
        Assert.Empty(host.Started);
        Assert.Contains("別の更新", File.ReadAllText(Path.Combine(_root, "result.txt")));
    }

    [Fact]
    public void 他のプロセスが動いていれば入れ替えず旧版を起動し直す()
    {
        (string install, string next) = MakeInstall();
        var host = new FakeHost { Others = { "Pane.exe" } };
        Assert.Equal(1, UpdateApplier.Run(Args(install), next, host));
        Assert.Equal("old-exe", File.ReadAllText(Path.Combine(install, "Pane.exe")));
        Assert.Contains("まだ動いている", Assert.Single(host.Notified));
        Assert.Equal(new[] { "--stay-resident" }, Assert.Single(host.Started).Args);
    }

    [Fact]
    public void 旧版が終わらなければ入れ替えない()
    {
        (string install, string next) = MakeInstall();
        var host = new FakeHost { OldExits = false };
        Assert.Equal(1, UpdateApplier.Run(Args(install), next, host));
        Assert.Equal("old-exe", File.ReadAllText(Path.Combine(install, "Pane.exe")));
        Assert.Single(host.Notified);
        Assert.Single(host.Started);
    }

    [Fact]
    public void 写すのに失敗したら戻して知らせて旧版を起動する()
    {
        (string install, string next) = MakeInstall();
        Dictionary<string, string> before = Snapshot(install);
        var host = new FakeHost();
        Assert.Equal(1, UpdateApplier.Run(Args(install), next, host, (_, _) => throw new IOException("失敗")));
        Assert.Equal(before, Snapshot(install));
        Assert.Single(host.Notified);
        Assert.Single(host.Started);
    }

    [Fact]
    public void 引数は往復できる()
    {
        UpdateApplierArgs original = Args(Path.Combine(_root, "導入先 with space"));
        UpdateApplierArgs parsed = UpdateApplierArgs.Parse(original.ToArguments())!;
        Assert.Equal(original with { Relaunch = parsed.Relaunch }, parsed);
        Assert.Equal(original.Relaunch, parsed.Relaunch);
        Assert.Null(UpdateApplierArgs.Parse(new[] { "--preload" }));
        Assert.Null(UpdateApplierArgs.Parse(new[] { "--apply-update", "--target", "x" }));
    }
}
