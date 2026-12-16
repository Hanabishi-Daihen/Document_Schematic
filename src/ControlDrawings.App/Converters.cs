using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ControlDrawings.Core;

namespace ControlDrawings.App;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class EmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>แสดงเมื่อค่า enum ตรงกับ ConverterParameter (คั่นหลายค่าด้วย ,)</summary>
public sealed class EnumToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        EnumEqualsConverter.Matches(value, parameter) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class EnumEqualsConverter : IValueConverter
{
    public static bool Matches(object? value, object? parameter) =>
        value is not null && parameter is string names &&
        names.Split(',').Any(n => string.Equals(n.Trim(), value.ToString(), StringComparison.Ordinal));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Matches(value, parameter);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class FileSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is FsItem { IsFolder: false } f ? Naming.FormatSize(f.Size) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>สีของป้ายชนิดไฟล์: parameter "bg" = พื้น, อื่นๆ = ตัวอักษร</summary>
public sealed class FileKindBadgeConverter : IValueConverter
{
    private static readonly Dictionary<FileKind, (string Bg, string Fg)> Colors = new()
    {
        [FileKind.Folder] = ("#EFE9DE", "#6E4410"),
        [FileKind.Pdf] = ("#F5DCDC", "#8F2F2F"),
        [FileKind.Excel] = ("#DCEFE9", "#1F5A4A"),
        [FileKind.Word] = ("#E3E6F3", "#2F3D73"),
        [FileKind.Cad] = ("#E3E6F3", "#2F3D73"),
        [FileKind.Image] = ("#F6E3C8", "#6E4410"),
        [FileKind.Other] = ("#E8E0D2", "#3D3D3A"),
    };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var (bg, fg) = value is FileKind k ? Colors[k] : Colors[FileKind.Other];
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(parameter as string == "bg" ? bg : fg));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class CheckStatusBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        new SolidColorBrush((Color)ColorConverter.ConvertFromString(value switch
        {
            CheckStatus.Passed => "#3F8F57",
            CheckStatus.Warning => "#B7791F",
            _ => "#B23A3A",
        }));

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class CheckStatusMarkConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        CheckStatus.Passed => "✓",
        CheckStatus.Warning => "!",
        _ => "✕",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
