namespace CableTray.Domain;

/// <summary>
/// 型号的自然排序：字母段按字典序、数字段按数值比。
/// 纯字符串排序会把 "YJV-4×120" 排到 "YJV-4×25" 前面（'1' &lt; '2'），
/// 型号一多，下拉列表就成了没法相邻比较的一堆。这里让 2.5 &lt; 10 &lt; 120。
/// </summary>
public sealed class ModelNaturalComparer : IComparer<string>
{
    public static readonly ModelNaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int i = 0, j = 0;

        while (i < x.Length && j < y.Length)
        {
            char cx = x[i], cy = y[j];

            if (char.IsAsciiDigit(cx) && char.IsAsciiDigit(cy))
            {
                int endX = SkipDigits(x, i);
                int endY = SkipDigits(y, j);

                int cmp = CompareNumber(x.AsSpan(i, endX - i), y.AsSpan(j, endY - j));
                if (cmp != 0) return cmp;

                i = endX;
                j = endY;
                continue;
            }

            int charCmp = char.ToUpperInvariant(cx).CompareTo(char.ToUpperInvariant(cy));
            if (charCmp != 0) return charCmp;

            i++;
            j++;
        }

        // 走到头的那一方更短，排前面
        return (x.Length - i).CompareTo(y.Length - j);
    }

    private static int SkipDigits(string s, int start)
    {
        int i = start;
        while (i < s.Length && char.IsAsciiDigit(s[i])) i++;
        return i;
    }

    /// <summary>按数值比较两段数字，避免 int 溢出：先比有效位数，再逐位比。</summary>
    private static int CompareNumber(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        a = TrimLeadingZeros(a);
        b = TrimLeadingZeros(b);

        if (a.Length != b.Length) return a.Length.CompareTo(b.Length);
        return a.SequenceCompareTo(b);
    }

    private static ReadOnlySpan<char> TrimLeadingZeros(ReadOnlySpan<char> span)
    {
        int i = 0;
        while (i < span.Length - 1 && span[i] == '0') i++;
        return span[i..];
    }
}
