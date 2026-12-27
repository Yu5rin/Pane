namespace Pane.Update;

/// <summary>ダウンロードして展開まで済ませた新版。</summary>
internal sealed record PreparedUpdate(UpdateVersion Version, string WorkDirectory, string NewRoot);

/// <summary>「今すぐ更新」の各段。Windows の画面に触れる部分は呼び出し側が持つ。</summary>
internal interface IUpdateInstallSteps
{
    string? CannotInstallReason();

    /// <summary>終了できない処理(出力中など)があれば、その理由。</summary>
    string? BusyReason();

    Task<UpdateCheck> CheckAsync();

    /// <summary>
    /// 未保存の編集の保存を確かめ、確かめ終えた画面から順に操作できなくする。
    /// 「キャンセル」か保存の失敗なら false。「保存しない」でも、ここでは何も捨てない。
    /// </summary>
    Task<bool> ConfirmUnsavedAndLockAsync();

    /// <summary>画面ごとの「本文が変わった回数」。</summary>
    Task<IReadOnlyDictionary<object, long>> CaptureEditRevisionsAsync();

    Task<PreparedUpdate> PrepareAsync(UpdateRelease release);

    /// <summary>適用する役を起動する。引き受けられたら null、だめなら理由。</summary>
    Task<string?> LaunchApplierAsync(PreparedUpdate prepared);

    /// <summary>引き受けられたあとの後始末(自動保存の破棄)と終了。取り返せないのはここだけ。</summary>
    void Commit();

    void Discard(PreparedUpdate prepared);

    /// <summary>操作できなくした画面を元に戻す。</summary>
    void Unlock();
}

/// <param name="Exiting">入れ替えを始めた(呼び出し元はこのあと終了する)。</param>
/// <param name="NoticeKind">知らせる種類("info" / "error")。知らせることが無ければ null。</param>
internal sealed record UpdateInstallResult(bool Exiting, string? NoticeKind, string? Text, Exception? Error = null);

/// <summary>
/// 「今すぐ更新」の順序(仕様書 第4.1a節)。順序を崩すとデータを失うので、ここに1つにまとめてテストで固定する。
///   ・保存の確認はダウンロードの前。「キャンセル」ならそこでやめる
///   ・確かめ終えた画面はすぐ操作できなくする(別の画面の確認に答えている間に編集されると、その分が消える)
///   ・ダウンロードの間に本文が変わったら中止する
///   ・自動保存の破棄と終了は、適用する役が引き受けたあとだけ
/// </summary>
internal static class UpdateInstallFlow
{
    public static async Task<UpdateInstallResult> RunAsync(IUpdateInstallSteps steps)
    {
        PreparedUpdate? prepared = null;
        bool exiting = false;
        try
        {
            if (steps.CannotInstallReason() is { } cannot) return Failed(cannot);
            if (steps.BusyReason() is { } busy) return Failed(busy);

            UpdateCheck check = await steps.CheckAsync();
            if (check.Status == UpdateCheckStatus.Error) return Failed(check.Message);
            if (check.Status != UpdateCheckStatus.Available) return new UpdateInstallResult(false, "info", check.Message);

            if (!await steps.ConfirmUnsavedAndLockAsync()) return new UpdateInstallResult(false, null, null);

            IReadOnlyDictionary<object, long> before = await steps.CaptureEditRevisionsAsync();
            prepared = await steps.PrepareAsync(check.Release!);
            IReadOnlyDictionary<object, long> after = await steps.CaptureEditRevisionsAsync();
            if (after.Any(p => !before.TryGetValue(p.Key, out long r) || r != p.Value))
                return Failed("ダウンロードの間に編集があったため、中止しました。保存してから、もう一度更新してください。");
            if (steps.BusyReason() is { } nowBusy) return Failed(nowBusy);

            if (await steps.LaunchApplierAsync(prepared) is { } failure) return Failed(failure);
            exiting = true;
            steps.Commit();
            return new UpdateInstallResult(true, null, null);
        }
        catch (Exception ex)
        {
            return Failed(UpdateClient.Describe(ex), ex);
        }
        finally
        {
            if (!exiting)
            {
                steps.Unlock();
                if (prepared is not null) steps.Discard(prepared);
            }
        }
    }

    private static UpdateInstallResult Failed(string reason, Exception? error = null)
        => new(false, "error", $"更新できませんでした：{reason}", error);
}
