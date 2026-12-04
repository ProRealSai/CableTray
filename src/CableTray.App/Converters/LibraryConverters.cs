using System.Globalization;
using System.Windows.Data;
using CableTray.Domain;

namespace CableTray.App.Converters;

/// <summary>把库记录的 Source（Builtin/User/Import）转成中文显示。</summary>
public sealed class SourceDisplayConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string source ? CableSource.ToDisplayName(source) : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>停用状态转文字。</summary>
public sealed class DisabledStateConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? "停用" : "启用";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
