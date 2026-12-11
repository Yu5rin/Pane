using Pane;
using Xunit;

namespace Pane.Tests;

// ログオン時の自動起動の登録が食い違っていても、Pane は何も言わなかった(2026-12 の点検)。
public class StartupRegistrationLogicTests
{
    private const string Own = @"C:\Users\YUGO\pane\publish\Pane.exe";

    [Fact]
    public void 引用符つきのコマンドから_exeと引数を取り出す()
    {
        (string exe, string args) = StartupRegistrationLogic.SplitCommand("\"C:\\Program Files\\Pane\\Pane.exe\" --preload");
        Assert.Equal(@"C:\Program Files\Pane\Pane.exe", exe);
        Assert.Equal("--preload", args);
    }

    [Fact]
    public void 引用符なしのコマンドは_exeの終わりで切る()
    {
        (string exe, string args) = StartupRegistrationLogic.SplitCommand(@"C:\Pane\Pane.exe --preload");
        Assert.Equal(@"C:\Pane\Pane.exe", exe);
        Assert.Equal("--preload", args);
    }

    [Fact]
    public void 同じexeを_preloadで起動する登録は正常()
    {
        Assert.Equal(StartupRegistrationState.Registered,
            StartupRegistrationLogic.Evaluate($"\"{Own}\" --preload", Own, null));
        // 大文字小文字・区切り文字の違いは同じとみなす
        Assert.Equal(StartupRegistrationState.Registered,
            StartupRegistrationLogic.Evaluate("\"c:/users/yugo/PANE/publish/pane.exe\" --PRELOAD", Own, true));
    }

    [Fact]
    public void 登録が無いか空なら_登録なし()
    {
        Assert.Equal(StartupRegistrationState.NotRegistered, StartupRegistrationLogic.Evaluate(null, Own, null));
        Assert.Equal(StartupRegistrationState.NotRegistered, StartupRegistrationLogic.Evaluate("  ", Own, null));
    }

    [Fact]
    public void 別の場所のexeを指していれば_別の場所()
    {
        Assert.Equal(StartupRegistrationState.OtherLocation,
            StartupRegistrationLogic.Evaluate("\"D:\\Tools\\Pane\\Pane.exe\" --preload", Own, null));
    }

    [Fact]
    public void preload引数が無ければ_常駐の起動にならない()
    {
        Assert.Equal(StartupRegistrationState.MissingPreloadArgument,
            StartupRegistrationLogic.Evaluate($"\"{Own}\"", Own, null));
    }

    [Fact]
    public void Windows側で無効にされていれば_無効()
    {
        Assert.Equal(StartupRegistrationState.DisabledByWindows,
            StartupRegistrationLogic.Evaluate($"\"{Own}\" --preload", Own, false));
    }

    [Theory]
    [InlineData(new byte[] { 0x02, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 0x06, 0, 0, 0 }, true)]
    [InlineData(new byte[] { 0x03, 0, 0, 0 }, false)]
    [InlineData(new byte[] { 0x07, 0, 0, 0 }, false)]
    public void StartupApprovedの先頭バイトで有効か無効かが分かる(byte[] value, bool enabled)
    {
        Assert.Equal(enabled, StartupRegistrationLogic.ParseApprovedEnabled(value));
    }

    [Fact]
    public void StartupApprovedの記録が無ければ_分からない_有効として扱う()
    {
        Assert.Null(StartupRegistrationLogic.ParseApprovedEnabled(null));
        Assert.Null(StartupRegistrationLogic.ParseApprovedEnabled(Array.Empty<byte>()));
    }

    [Fact]
    public void 設定画面の文面は_正常なときだけ出さない()
    {
        Assert.Null(StartupRegistrationLogic.DescribeForSettings(StartupRegistrationState.Registered));
        foreach (var state in new[] { StartupRegistrationState.NotRegistered, StartupRegistrationState.OtherLocation,
                     StartupRegistrationState.MissingPreloadArgument, StartupRegistrationState.DisabledByWindows })
        {
            Assert.False(string.IsNullOrWhiteSpace(StartupRegistrationLogic.DescribeForSettings(state)));
        }
    }

    [Fact]
    public void 常駐の依頼の行は_ファイルのパスとして解釈されない形()
    {
        Assert.True(SingleInstanceProtocol.IsResidentRequest(SingleInstanceProtocol.ResidentRequestLine));
        Assert.False(SingleInstanceProtocol.IsResidentRequest(@"C:\docs\a.md"));
        Assert.False(SingleInstanceProtocol.IsResidentRequest(null));
        Assert.False(SingleInstanceProtocol.IsResidentRequest(""));
        // Windows のパスには制御文字を使えない(古い版が受け取っても、存在しないパスを開こうとするだけ)
        Assert.True(char.IsControl(SingleInstanceProtocol.ResidentRequestLine[0]));
    }
}
