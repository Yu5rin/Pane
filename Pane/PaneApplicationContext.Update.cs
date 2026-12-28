using System.Text.Json;
using Pane.Update;

namespace Pane;

/// <summary>本体のウィンドウと設定ウィンドウから、更新の処理を呼ぶ口。</summary>
internal interface IUpdateHost
{
    /// <summary>画面からの update-* のメッセージ。結果は <paramref name="reply"/> で返す。</summary>
    void HandleUpdateMessage(string type, JsonElement message, Action<object> reply);

    bool HasUnsavedDocuments();

    /// <summary>入れ替えを進めている最中。ウィンドウは閉じさせない。</summary>
    bool IsUpdating { get; }

    /// <summary>
    /// 用意した新版への入れ替えを始め、このプロセスを終了する(dist の修復から呼ぶ)。
    /// </summary>
    /// <returns>始められなかったときの理由。始めたときは null。</returns>
    Task<string?> ApplyPreparedAsync(PreparedUpdate prepared);
}

/// <summary>
/// 更新の画面の流れ(仕様書 第4.1a節)。Sash と同じく、起動時の確認では帯のボタンで知らせるだけにし、
/// 入れ替えは利用者が「今すぐ更新」を選んだときにだけ行う。
/// </summary>
internal sealed partial class PaneApplicationContext : IUpdateHost
{
    /// <summary>起動時の確認で見つかった新しい版。帯に出し続ける。</summary>
    private string? _availableVersion;

    /// <summary>最後に配布元へ問い合わせた時刻。常駐したままの再確認に使う。</summary>
    private DateTime _lastUpdateCheckAt = DateTime.MinValue;

    /// <summary>常駐したまま使い続けている場合に、次の確認までどれだけ空けるか。</summary>
    private static readonly TimeSpan UpdateRecheckInterval = TimeSpan.FromHours(24);

    /// <summary>入れ替えを進めている最中か。この間に届いたファイルは開かず、知らせる。</summary>
    private bool _updating;

    /// <summary>更新のあとの起動なら、更新前の版。知らせたら null にする。</summary>
    private string? _updatedFrom;

    /// <summary>更新した直後の起動。起動時の確認をしない。</summary>
    private bool _launchedByUpdate;

    bool IUpdateHost.HasUnsavedDocuments() => HasUnsavedDocuments();

    bool IUpdateHost.IsUpdating => _updating;

    void IUpdateHost.HandleUpdateMessage(string type, JsonElement message, Action<object> reply)
    {
        switch (type)
        {
            case "update-check":
                _ = CheckManuallyAsync(reply);
                break;
            case "update-install":
                _ = InstallUpdateAsync(reply);
                break;
            case "update-open-page":
                OpenUpdateHomePage();
                break;
            case "update-save-source":
                SaveUpdateSource(message, reply);
                break;
        }
    }

    /// <summary>画面へ送る知らせ。プロパティ名がそのまま JSON の名前になる。</summary>
    private sealed record UpdateNotice(string kind, string text)
    {
        public string type => "update-notice";
    }

    private static object Notice(string kind, string text) => new UpdateNotice(kind, text);

    /// <summary>手動の確認。</summary>
    private async Task CheckManuallyAsync(Action<object> reply)
    {
        try
        {
            reply(Notice("progress", "更新を確認しています…"));
            UpdateCheck result = await UpdateService.CheckAsync(SettingsService.Load());
            switch (result.Status)
            {
                case UpdateCheckStatus.Available:
                    string? reason = UpdateService.CannotInstallReason();
                    reply(Notice("clear", ""));
                    reply(new
                    {
                        type = "update-ask",
                        current = UpdateService.CurrentVersion.ToString(),
                        latest = result.Release!.Version.ToString(),
                        notes = result.Release.Notes ?? "",
                        canInstall = reason is null,
                        reason = reason ?? "",
                    });
                    break;
                case UpdateCheckStatus.Error:
                    reply(Notice("error", $"更新を確認できませんでした：{result.Message}"));
                    break;
                default:
                    reply(Notice("info", result.Message));
                    break;
            }
        }
        catch (Exception ex)
        {
            Logger.WriteException("更新の確認に失敗", ex);
            reply(Notice("error", $"更新を確認できませんでした：{UpdateClient.Describe(ex)}"));
        }
    }

    /// <summary>通知領域の「更新を確認」を処理している最中。続けて押されても重ねない。</summary>
    private bool _checkingFromTray;

    /// <summary>
    /// 通知領域の「更新を確認」。設定画面は出さず、新しい版があればそのまま入れ替える(仕様書 第4.1a節)。
    /// ウィンドウが1枚も無いことがあるので、途中経過は吹き出し、失敗はダイアログで知らせる。
    /// </summary>
    private async Task UpdateFromTrayAsync()
    {
        if (_checkingFromTray || _updating) return;
        _checkingFromTray = true;
        try
        {
            _trayIcon?.Notify("更新を確認しています…");
            UpdateCheck result = await UpdateService.CheckAsync(SettingsService.Load());
            if (result.Status == UpdateCheckStatus.Error)
            {
                ShowTrayUpdateError($"更新を確認できませんでした：{result.Message}");
                return;
            }
            if (result.Status != UpdateCheckStatus.Available)
            {
                _trayIcon?.Notify(result.Message);
                return;
            }

            string latest = result.Release!.Version.ToString();
            if (UpdateService.CannotInstallReason() is { } reason)
            {
                DialogResult open = MessageBox.Show($"新しい版 {latest} があります。\n\n{reason}\n\n配布元を開きますか？", "Pane",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (open == DialogResult.Yes) OpenUpdateHomePage();
                return;
            }

            _trayIcon?.Notify($"新しい版 {latest} に更新します。終わると Pane が再起動します。");
            await InstallUpdateAsync(message =>
            {
                if (message is UpdateNotice { kind: "error" } failed) ShowTrayUpdateError(failed.text);
                else if (message is UpdateNotice notice) _trayIcon?.Notify(notice.text);
            });
        }
        catch (Exception ex)
        {
            Logger.WriteException("通知領域からの更新に失敗", ex);
            ShowTrayUpdateError($"更新できませんでした：{UpdateClient.Describe(ex)}");
        }
        finally
        {
            _checkingFromTray = false;
        }
    }

    private static void ShowTrayUpdateError(string text)
        => MessageBox.Show(text, "Pane", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private static void OpenUpdateHomePage()
    {
        string? url = UpdateService.HomeUrl(SettingsService.Load());
        if (url is null) return;
        try
        {
            using var process = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Logger.WriteException("配布元を開けなかった", ex);
        }
    }

    /// <summary>確認先を保存する。使えない値は保存せず、理由を返す。</summary>
    private static void SaveUpdateSource(JsonElement message, Action<object> reply)
    {
        string value = message.TryGetProperty("value", out JsonElement v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()!.Trim() : "";
        try
        {
            if (UpdateService.Config(SettingsService.Load()).ManagedSource) return;
            _ = UpdateSource.Parse(value);
            SettingsService.Update(s => s.UpdateSource = value);
            reply(new { type = "update-source-result", ok = true, error = "", value });
        }
        catch (UpdateException ex)
        {
            reply(new { type = "update-source-result", ok = false, error = ex.Message, value });
        }
        catch (Exception ex)
        {
            Logger.WriteException("更新の確認先の保存に失敗", ex);
            reply(new { type = "update-source-result", ok = false, error = "保存できませんでした。", value });
        }
    }

    /// <summary>開いている画面すべて(本体と設定)へ送る。</summary>
    private void BroadcastUpdate(object message)
    {
        foreach (MainForm window in _windows.Where(w => !w.IsDisposed && w.IsReadyToUse)) window.PostUpdate(message);
        if (_settingsWindow is { IsDisposed: false, Visible: true }) _settingsWindow.PostUpdate(message);
    }

    /// <summary>「今すぐ更新」。順序は <see cref="UpdateInstallFlow"/> が持つ。</summary>
    private async Task InstallUpdateAsync(Action<object> reply)
    {
        if (!UpdateService.TryBeginApply()) return;
        var result = new UpdateInstallResult(false, null, null);
        try
        {
            result = await UpdateInstallFlow.RunAsync(new InstallSteps(this));
            if (result.Error is { } error) Logger.WriteException("更新の適用に失敗", error);
            else if (result.NoticeKind == "error") Logger.Warn(result.Text!);
            if (result.NoticeKind is { } kind) reply(Notice(kind, result.Text!));
        }
        finally
        {
            if (!result.Exiting) UpdateService.EndApply();
        }
    }

    private sealed class InstallSteps(PaneApplicationContext context) : IUpdateInstallSteps
    {
        private readonly AppSettings _settings = SettingsService.Load();

        public string? CannotInstallReason() => UpdateService.CannotInstallReason();

        public string? BusyReason() => context.BusyReason();

        public Task<UpdateCheck> CheckAsync() => UpdateService.CheckAsync(_settings);

        public async Task<bool> ConfirmUnsavedAndLockAsync()
        {
            context._updating = true;
            var windows = context._windows.Where(w => !w.IsDisposed).ToList();
            var open = new { type = "update-progress-modal", open = true, percent = -1 };
            foreach (MainForm window in windows.Where(w => !w.IsDirty)) window.PostUpdate(open);
            foreach (MainForm window in windows.Where(w => w.IsDirty))
            {
                WindowChrome.ForceActivate(window);
                if (!await window.ConfirmDiscardForUpdateAsync()) return false;
                window.PostUpdate(open);
            }
            context.BroadcastUpdate(open);
            return true;
        }

        public async Task<IReadOnlyDictionary<object, long>> CaptureEditRevisionsAsync()
        {
            var revisions = new Dictionary<object, long>();
            foreach (MainForm window in context._windows.Where(w => !w.IsDisposed && w.IsReadyToUse).ToList())
                revisions[window] = await window.QueryEditRevisionAsync();
            return revisions;
        }

        public Task<PreparedUpdate> PrepareAsync(UpdateRelease release)
        {
            var progress = new Progress<int>(p =>
            {
                if (context._updating) context.BroadcastUpdate(new { type = "update-progress-modal", open = true, percent = p });
            });
            return UpdateService.PrepareAsync(_settings, release, progress);
        }

        public Task<string?> LaunchApplierAsync(PreparedUpdate prepared) => context.LaunchApplierAsync(prepared);

        public void Commit() => context.ExitForUpdate();

        public void Discard(PreparedUpdate prepared) => UpdateService.Discard(prepared.WorkDirectory);

        public void Unlock()
        {
            context._updating = false;
            context.BroadcastUpdate(new { type = "update-progress-modal", open = false, percent = -1 });
        }
    }

    /// <summary>終了できない処理があれば、その理由。</summary>
    private string? BusyReason()
    {
        if (_windows.Any(w => !w.IsDisposed && w.IsExporting)) return "エクスポートしています。終わってから更新してください。";
        if (_cssEditorWindow is { IsDisposed: false, IsDirty: true })
            return "カスタムCSSの作成画面に保存していない変更があります。保存するか閉じてから更新してください。";
        return null;
    }

    /// <summary>
    /// dist の修復からの入れ替え。画面の部品(dist)が欠けているので小窓は使えず、ウィンドウごと
    /// 操作できなくしてから、未保存の変更を確かめ直す。ここでは自動保存を捨てない
    /// (「保存しない」と尋ねていないため)。
    /// </summary>
    async Task<string?> IUpdateHost.ApplyPreparedAsync(PreparedUpdate prepared)
    {
        _updating = true;
        List<Form> forms = _windows.Cast<Form>().Append(_settingsWindow!).Append(_cssEditorWindow!)
            .Where(f => f is { IsDisposed: false, Enabled: true }).ToList();
        foreach (Form form in forms) form.Enabled = false;
        bool exiting = false;
        try
        {
            const string changed = "保存していない変更があります。保存してから、もう一度やり直してください。";
            if (HasUnsavedDocuments()) return changed;
            if (BusyReason() is { } busy) return busy;
            if (await LaunchApplierAsync(prepared) is { } failure) return failure;
            if (HasUnsavedDocuments())
            {
                // 引き受けた側は、終了を待ちきれずに入れ替えをやめる
                SaveReopenAfterUpdateRecord(null);
                return changed;
            }
            exiting = true;
            ShutdownForUpdate();
            return null;
        }
        finally
        {
            if (!exiting)
            {
                foreach (Form form in forms.Where(f => !f.IsDisposed)) form.Enabled = true;
                _updating = false;
            }
        }
    }

    private async Task<string?> LaunchApplierAsync(PreparedUpdate prepared)
    {
        // 開き直すファイルは、適用する役が引き受ける前に控える(引き受けられなければ消す)
        List<string> reopen = UpdateRestartLogic.CollectReopenPaths(
            _windows.Where(w => !w.IsDisposed).SelectMany(w => w.GetOpenFilePaths()), Array.Empty<string?>());
        SaveReopenAfterUpdateRecord(reopen);

        bool accepted = false;
        try
        {
            string? failure = await UpdateService.LaunchApplierAsync(prepared, IsResident());
            accepted = failure is null;
            return failure;
        }
        finally
        {
            if (!accepted) SaveReopenAfterUpdateRecord(null);
        }
    }

    private void ExitForUpdate()
    {
        // ここで初めて、入れ替えを始められたと確かめられた。「保存しない」と答えた分の自動保存を捨てる
        foreach (MainForm window in _windows.Where(w => !w.IsDisposed)) window.DiscardAutoSaveSnapshots();
        ShutdownForUpdate();
    }

    /// <summary>ウィンドウが使える状態になったら、帯と更新後の知らせを出す。</summary>
    private void OnWindowReadyForUpdate(MainForm window)
    {
        if (_availableVersion is { } version) window.PostUpdate(new { type = "update-banner", version });
        TryShowUpdatedNotice(window);
    }

    /// <summary>更新のあとの起動で、版が変わったことを知らせる。1回きり。</summary>
    private void TryShowUpdatedNotice(MainForm window)
    {
        UpdateVersion current = UpdateService.CurrentVersion;
        string? from = _updatedFrom;
        _updatedFrom = null;
        // v1.6.1 までの「新しい版を自動で入れる」で入れ替わったときの控え
        string? legacyTag = SettingsService.Load().AutoUpdatedNoticeTag;
        if (legacyTag is not null)
        {
            try { SettingsService.Update(s => s.AutoUpdatedNoticeTag = null); }
            catch (Exception ex) { Logger.Debug($"更新の控えを消せなかった: {ex.GetType().Name}"); }
        }

        if (from is not null && UpdateVersion.TryParse(from, out UpdateVersion previous) && current > previous)
            window.PostUpdate(Notice("info", $"Pane を {previous} から {current} に更新しました"));
        else if (legacyTag is not null && UpdateVersion.TryParse(legacyTag, out UpdateVersion tag) && current >= tag)
            window.PostUpdate(Notice("info", $"Pane を {current} に更新しました"));
    }

    /// <summary>
    /// 起動時の確認。見つかっても小窓は出さず、帯に出すだけ。失敗は記録だけする。
    /// preload の待機中と、更新した直後の起動では行わない。
    /// </summary>
    private async Task CheckUpdateOnStartupAsync()
    {
        if (_preload && _initialOpenPending) return;
        if (_launchedByUpdate) return;
        // 画面の撮影や自動の確認では通信しない
        if (Environment.GetEnvironmentVariable("PANE_NO_UPDATE_CHECK") is { Length: > 0 }) return;
        try
        {
            AppSettings settings = SettingsService.Load();
            UpdateConfig config = UpdateService.Config(settings);
            if (config.Disabled || !config.CheckOnStartup) return;

            _lastUpdateCheckAt = DateTime.UtcNow;
            UpdateCheck result = await UpdateService.CheckAsync(settings);
            if (result.Status != UpdateCheckStatus.Available) return;
            _availableVersion = result.Release!.Version.ToString();
            BroadcastUpdate(new { type = "update-banner", version = _availableVersion });
        }
        catch (Exception ex)
        {
            Logger.WriteException("起動時の更新確認に失敗", ex);
        }
    }

    /// <summary>起動時の更新確認のタイマーを動かす。既に動いていれば何もしない。</summary>
    private void StartStartupUpdateCheckTimer()
    {
        if (_startupUpdateCheckTimer.Enabled) return;
        _startupUpdateCheckTimer.Start();
    }

    /// <summary>常駐したまま使い続けている場合に、前回の確認から十分に空いていれば確認し直す。</summary>
    private void RecheckUpdateIfDue()
    {
        if (_lastUpdateCheckAt == DateTime.MinValue) return;
        if (DateTime.UtcNow - _lastUpdateCheckAt < UpdateRecheckInterval) return;
        _launchedByUpdate = false;
        StartStartupUpdateCheckTimer();
    }
}
