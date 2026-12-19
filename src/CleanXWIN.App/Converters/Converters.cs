namespace CleanXWIN.App.Converters;

using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using CleanXWIN.Domain.Models;
using CleanXWIN.Shared;

/// <summary>Shows an element only when the bound boolean is false.</summary>
public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Visibility.Collapsed;
}

/// <summary>Formats a byte count with binary units.</summary>
public sealed class BytesToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            long bytes => Humanize.Bytes(bytes),
            int bytes => Humanize.Bytes(bytes),
            ulong bytes => Humanize.Bytes((long)bytes),
            _ => "-",
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Formats a date as a relative description.</summary>
public sealed class RelativeTimeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DateTime utc ? Humanize.Relative(utc) : "Never";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Maps a safety level to an accent brush.</summary>
public sealed class SafetyLevelToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var brush = value switch
        {
            SafetyLevel.Safe => "#22C55E",
            SafetyLevel.Caution => "#F59E0B",
            SafetyLevel.Risky => "#EF4444",
            _ => "#94A3B8",
        };

        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(brush));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Maps a safety level to a label.</summary>
public sealed class SafetyLevelToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            SafetyLevel.Safe => "Safe",
            SafetyLevel.Caution => "Review",
            SafetyLevel.Risky => "Never",
            _ => "Unknown",
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Maps a finding severity to a brush.</summary>
public sealed class SeverityToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var brush = value switch
        {
            FindingSeverity.High => "#EF4444",
            FindingSeverity.Medium => "#F59E0B",
            FindingSeverity.Low => "#22D3EE",
            _ => "#94A3B8",
        };

        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(brush));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Collapses the element when the bound value is null.</summary>
public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Collapses the element when the bound string is null or empty.</summary>
public sealed class EmptyStringToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Maps a coarse status string (success/failed/pending) to a brush.</summary>
public sealed class StatusToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value?.ToString()?.ToLowerInvariant() ?? string.Empty;
        var brush = text switch
        {
            var t when t.Contains("success") || t.Contains("completed") || t.Contains("enabled") || t.Contains("healthy") || t.Contains("created") => "#22C55E",
            var t when t.Contains("fail") || t.Contains("error") || t.Contains("blocked") || t.Contains("critical") => "#EF4444",
            var t when t.Contains("partial") || t.Contains("warn") || t.Contains("review") || t.Contains("cancel") || t.Contains("paused") => "#F59E0B",
            _ => "#22D3EE",
        };

        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(brush));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Formats a 0..1 double as a percentage.</summary>
public sealed class PercentToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is double percent ? $"{percent:0.#}%" : "-";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
