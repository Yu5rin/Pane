namespace Pane;

/// <summary>
/// 仕様書 第6章で定めるエンコーディング。既定はUTF-8(BOMなし)。
///
/// <see cref="TextFileService"/>から独立したファイルに置いているのは、
/// <see cref="EncodingLossGuard"/>(Shift_JISで表現できない文字の検知)がPane.Tests側で
/// テストされるため。TextFileService自体はFile.ReadAllBytes等に依存しておりテスト対象へは
/// 取り込めないが、この列挙型そのものは通信・ファイルに一切触れないため単独で取り込める。
/// </summary>
internal enum FileEncodingKind
{
    Utf8,
    Utf8Bom,
    Utf16Le,
    Utf16Be,
    ShiftJis,
}

/// <summary>文字コードを指定して開き直すとき(仕様書 第6.1節)の、先頭のBOMの扱い。</summary>
internal static class EncodingBom
{
    /// <summary>
    /// 指定した文字コードのBOMが先頭にあれば、その長さ(読み飛ばすバイト数)。無ければ0。
    /// 違う文字コードのBOMは読み飛ばさない(指定された文字コードでそのまま読む)。
    /// </summary>
    internal static int Length(ReadOnlySpan<byte> bytes, FileEncodingKind kind)
    {
        ReadOnlySpan<byte> bom = kind switch
        {
            FileEncodingKind.Utf8 or FileEncodingKind.Utf8Bom => [0xEF, 0xBB, 0xBF],
            FileEncodingKind.Utf16Le => [0xFF, 0xFE],
            FileEncodingKind.Utf16Be => [0xFE, 0xFF],
            _ => [],
        };
        return bom.Length > 0 && bytes.StartsWith(bom) ? bom.Length : 0;
    }
}
