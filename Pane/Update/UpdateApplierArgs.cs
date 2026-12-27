using System.Globalization;

namespace Pane.Update;

/// <summary>
/// 旧版の本体が、展開した新版の exe を「適用する役」として起動するときの引数。
///
/// 【配った版との約束。後の版で名前や意味を変えない】
/// 呼ぶ側は「今入っている版」、受ける側は「これから入る版」で、版が違う。ここを変えると、
/// 配り終えた版から新しい版へ上がれなくなる。増やすときは、無くても動く引数にする。
///
///   Pane.exe --apply-update --target &lt;導入先&gt; --wait-pid &lt;旧版のPID&gt; --ready-event &lt;合図の名前&gt;
///            --data &lt;data フォルダ&gt; --result &lt;失敗の理由を書くファイル&gt; --from &lt;旧版&gt; --to &lt;新版&gt;
///            [--relaunch --stay-resident|--preload]
///
/// 合図は名前付きの手動リセットイベント(名前は "Local\Pane.UpdateReady." で始まる)。旧版が作り、
/// 適用する役が「引き受けた」ときに立てる。旧版はこれを受けてから終了する。
/// 入れ替えのあと、新版は --updated-from &lt;旧版&gt; を付けて起動する。
/// </summary>
internal sealed record UpdateApplierArgs(
    string Target, int WaitPid, string ReadyEvent, string DataFolder, string ResultFile,
    string From, string To, IReadOnlyList<string> Relaunch)
{
    public const string ApplyArg = "--apply-update";
    public const string UpdatedFromArg = "--updated-from";
    public const string ReadyEventPrefix = @"Local\Pane.UpdateReady.";

    public List<string> ToArguments()
    {
        var args = new List<string>
        {
            ApplyArg, "--target", Target, "--wait-pid", WaitPid.ToString(CultureInfo.InvariantCulture),
            "--ready-event", ReadyEvent, "--data", DataFolder, "--result", ResultFile, "--from", From, "--to", To,
        };
        foreach (string relaunch in Relaunch) { args.Add("--relaunch"); args.Add(relaunch); }
        return args;
    }

    /// <summary>適用する役としての起動でなければ null。必要な値が欠けていても null。</summary>
    public static UpdateApplierArgs? Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0 || args[0] != ApplyArg) return null;
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var relaunch = new List<string>();
        for (int i = 1; i + 1 < args.Count; i += 2)
        {
            if (args[i] == "--relaunch") relaunch.Add(args[i + 1]);
            else values[args[i]] = args[i + 1];
        }
        string? Get(string name) => values.TryGetValue(name, out string? v) && v.Length > 0 ? v : null;
        if (Get("--target") is not { } target || Get("--ready-event") is not { } ready
            || !int.TryParse(Get("--wait-pid"), NumberStyles.None, CultureInfo.InvariantCulture, out int pid))
            return null;
        return new UpdateApplierArgs(target, pid, ready, Get("--data") ?? "", Get("--result") ?? "",
            Get("--from") ?? "", Get("--to") ?? "", relaunch);
    }
}
