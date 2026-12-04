namespace CableTray.Domain;

/// <summary>
/// 型号下拉项的轻量投影。清单需要型号、类型、外径，还需要芯数与截面——
/// 有了这两项，清单才能按「类别 + 芯数 + 线径」把候选缩到几条，
/// 不用再把整个库记录（厂家、备注、时间戳）搬进 ViewModel。
/// </summary>
public sealed record CableSpecOption(
    int Id,
    string Model,
    CableKind Kind,
    double OuterDiameter,
    int? CoreCount = null,
    double? CrossSection = null)
{
    /// <summary>
    /// 可编辑下拉选中后回写到 Text 的就是这个值，必须是纯型号。
    /// 落到 record 自动生成的 ToString 上，型号格会被写成一整串字段。
    /// </summary>
    public override string ToString() => Model;
}
