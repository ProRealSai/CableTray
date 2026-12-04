namespace CableTray.Domain;

/// <summary>
/// 由型号推断线缆类型（电缆 / 电线）。用户不需要查表：型号本身已经说明它是什么线。
/// 规则按型号的字母前缀匹配，前面的阻燃 / 耐火 / 低烟无卤等前缀会被跳过（如 ZR-YJV、WDZ-KYJY）。
/// 匹配不上时按「电缆」处理。
/// </summary>
public static class CableModelClassifier
{
    // 顺序不能随意调整：先匹配更具体的家族，再落到泛用家族（如 BVR 在 BV 之前）。
    private static readonly (string Prefix, CableKind Kind)[] Families =
    [
        // 控制电缆、计算机电缆：均属电缆（多芯护套）
        ("KVVP", CableKind.Cable),
        ("KVV", CableKind.Cable),
        ("KYJV", CableKind.Cable),
        ("KYJY", CableKind.Cable),
        ("KFF", CableKind.Cable),
        ("KFG", CableKind.Cable),
        ("DJY", CableKind.Cable),
        ("DJV", CableKind.Cable),

        // 弱电线缆：双绞线、同轴、光缆
        ("UTP", CableKind.Cable),
        ("FTP", CableKind.Cable),
        ("SFTP", CableKind.Cable),
        ("STP", CableKind.Cable),
        ("SYV", CableKind.Cable),
        ("SYWV", CableKind.Cable),
        ("GYTA", CableKind.Cable),
        ("GYTS", CableKind.Cable),
        ("GYXTW", CableKind.Cable),
        ("CAT5", CableKind.Cable),
        ("CAT6", CableKind.Cable),
        ("CAT7", CableKind.Cable),

        // 软护套电缆
        ("RVVP", CableKind.Cable),
        ("RVV", CableKind.Cable),

        // 单芯布电线 / 软线。BLV 是铝芯，必须写在 BV 之前：
        // 虽然 "BLV" 并不以 "BV" 开头，但两条规则相邻时先写更具体的，后来人不容易看错。
        ("BLV", CableKind.Wire),
        ("BVR", CableKind.Wire),
        ("BV", CableKind.Wire),
        ("BYJ", CableKind.Wire),
        ("BX", CableKind.Wire),
        ("RVS", CableKind.Wire),
        ("RVB", CableKind.Wire),
        ("RV", CableKind.Wire),

        // 电力电缆：交联 / 聚氯乙烯绝缘及铝芯变种
        ("YJV", CableKind.Cable),
        ("YJLV", CableKind.Cable),
        ("YJY", CableKind.Cable),
        ("YJLY", CableKind.Cable),
        ("VV", CableKind.Cable),
        ("VLV", CableKind.Cable),
        ("VVR", CableKind.Cable),
        ("BTTZ", CableKind.Cable),
        ("BBTRZ", CableKind.Cable),
        // 连字符会被 Tokenize 切掉："NG-A-4×50" 得到 ["NG","A"]，
        // 所以这里只能写 "NG"；写 "NG-A" 永远匹配不上。
        ("NG", CableKind.Cable)
    ];

    /// <summary>按型号推断类型，无法判定时按电缆处理。</summary>
    public static CableKind ClassifyKind(string? model) => TryClassifyKind(model, out var kind) ? kind : CableKind.Cable;

    /// <summary>
    /// 尝试按型号推断类型。返回 false 表示命名规则没有命中任何已知家族，
    /// 此时 <paramref name="kind"/> 为默认的电缆。导入校验靠它区分
    /// 「确实属于另一类」和「压根没认出来」——前者是错误，后者只提示。
    /// </summary>
    public static bool TryClassifyKind(string? model, out CableKind kind)
    {
        kind = CableKind.Cable;
        if (string.IsNullOrWhiteSpace(model)) return false;

        foreach (string token in Tokenize(model))
        {
            foreach (var (prefix, family) in Families)
            {
                if (token.StartsWith(prefix, StringComparison.Ordinal))
                {
                    kind = family;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// 把型号切成字母片段，跳过多芯规格与阻燃前缀。
    /// "WDZ-YJV-4×50" → ["WDZ", "YJV"]；"KVV-4X2.5" → ["KVV"]。
    /// </summary>
    private static IEnumerable<string> Tokenize(string model)
    {
        var buffer = new System.Text.StringBuilder();

        foreach (char ch in model.ToUpperInvariant())
        {
            if (ch is >= 'A' and <= 'Z')
            {
                buffer.Append(ch);
            }
            else if (buffer.Length > 0)
            {
                yield return buffer.ToString();
                buffer.Clear();
            }
        }

        if (buffer.Length > 0) yield return buffer.ToString();
    }
}
