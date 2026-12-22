using Pane;
using Xunit;

namespace Pane.Tests;

public class EncodingBomTests
{
    [Fact]
    public void 指定した文字コードのBOMだけを読み飛ばす()
    {
        byte[] utf8 = [0xEF, 0xBB, 0xBF, 0x41];
        Assert.Equal(3, EncodingBom.Length(utf8, FileEncodingKind.Utf8));
        Assert.Equal(3, EncodingBom.Length(utf8, FileEncodingKind.Utf8Bom));
        Assert.Equal(0, EncodingBom.Length(utf8, FileEncodingKind.ShiftJis));
        Assert.Equal(0, EncodingBom.Length(utf8, FileEncodingKind.Utf16Le));
        Assert.Equal(2, EncodingBom.Length([0xFF, 0xFE, 0x41, 0x00], FileEncodingKind.Utf16Le));
        Assert.Equal(0, EncodingBom.Length([0x41], FileEncodingKind.Utf8));
    }
}
