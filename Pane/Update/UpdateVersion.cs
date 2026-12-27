using System.Globalization;

namespace Pane.Update;

/// <summary>
/// 版(1.2.3)。タグの v の有無や前後の空白は無視する。比較は数値の大小で行う(1.10.0 &gt; 1.9.0)。
/// 「-beta」などの付いた版は、正式版と混ぜないよう解釈しない。
/// </summary>
internal readonly record struct UpdateVersion(int Major, int Minor, int Patch) : IComparable<UpdateVersion>
{
    public static bool TryParse(string? text, out UpdateVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        string s = text.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        // InformationalVersion の "+コミット" は版の一部ではない
        int plus = s.IndexOf('+');
        if (plus >= 0) s = s[..plus];

        // 4つ目(アセンブリの版の Revision)は無視する
        string[] parts = s.Split('.');
        if (parts.Length is < 2 or > 4) return false;

        var numbers = new int[4];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i])) return false;
        }

        version = new UpdateVersion(numbers[0], numbers[1], numbers[2]);
        return true;
    }

    public int CompareTo(UpdateVersion other) =>
        Major != other.Major ? Major.CompareTo(other.Major)
        : Minor != other.Minor ? Minor.CompareTo(other.Minor)
        : Patch.CompareTo(other.Patch);

    public static bool operator >(UpdateVersion a, UpdateVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(UpdateVersion a, UpdateVersion b) => a.CompareTo(b) < 0;
    public static bool operator >=(UpdateVersion a, UpdateVersion b) => a.CompareTo(b) >= 0;
    public static bool operator <=(UpdateVersion a, UpdateVersion b) => a.CompareTo(b) <= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
