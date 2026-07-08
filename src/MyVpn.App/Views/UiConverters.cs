using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;

namespace MyVpn.App.Views;

public sealed class LatencyBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var ms = ExtractLatency(value);

        if (ms < 0)
            return Brush.Parse("#8D97B8");

        if (ms <= 80)
            return Brush.Parse("#69F083");

        if (ms <= 150)
            return Brush.Parse("#B8F56B");

        if (ms <= 300)
            return Brush.Parse("#FFB84D");

        return Brush.Parse("#FF5F86");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Avalonia.Data.BindingOperations.DoNothing;

    private static int ExtractLatency(object? value)
    {
        if (value is null)
            return -1;

        if (value is int i)
            return i;

        if (value is long l)
            return l > int.MaxValue ? int.MaxValue : (int)l;

        if (value is double d)
            return (int)Math.Round(d);

        var s = value.ToString();
        if (string.IsNullOrWhiteSpace(s))
            return -1;

        s = s.Replace("ms", string.Empty, StringComparison.OrdinalIgnoreCase).Trim();
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : -1;
    }
}

public sealed class FlagVisualConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var code = NormalizeCode(value?.ToString());

        return code switch
        {
            "RU" => HorizontalFlag("#FFFFFF", "#2448D8", "#D52B1E"),
            "NL" => HorizontalFlag("#AE1C28", "#FFFFFF", "#21468B"),
            "DE" => HorizontalFlag("#000000", "#DD0000", "#FFCE00"),
            "FR" => VerticalFlag("#0055A4", "#FFFFFF", "#EF4135"),
            "IT" => VerticalFlag("#009246", "#FFFFFF", "#CE2B37"),
            "JP" => JapanFlag(),
            "CA" => CanadaFlag(),
            "US" => UsFlag(),
            "SG" => HorizontalFlag("#EF3340", "#EF3340", "#FFFFFF"),
            "GB" or "UK" => UnitedKingdomFlag(),
            _ => GlobeFallback()
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Avalonia.Data.BindingOperations.DoNothing;

    private static string NormalizeCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return string.Empty;

        var trimmed = raw.Trim();
        if (TryCountryCodeFromFlagEmoji(trimmed, out var flagCode))
            return flagCode;

        var code = trimmed.ToUpperInvariant();

        if (code.Length > 2)
        {
            if (code.Contains("RUSSIA") || code.Contains("MOSCOW")) return "RU";
            if (code.Contains("NETHERLAND") || code.Contains("AMSTERDAM")) return "NL";
            if (code.Contains("GERMANY") || code.Contains("FRANKFURT")) return "DE";
            if (code.Contains("FRANCE") || code.Contains("PARIS")) return "FR";
            if (code.Contains("ITALY") || code.Contains("MILAN")) return "IT";
            if (code.Contains("JAPAN") || code.Contains("TOKYO")) return "JP";
            if (code.Contains("CANADA") || code.Contains("TORONTO")) return "CA";
            if (code.Contains("SINGAPORE")) return "SG";
            if (code.Contains("UNITED KINGDOM") || code.Contains("LONDON") || code.Contains(" UK")) return "GB";
            if (code.Contains("UNITED STATES") || code.Contains("NEW YORK") || code.Contains(" USA") || code.Contains(" US")) return "US";

            return string.Empty;
        }

        return code;
    }

    private static bool TryCountryCodeFromFlagEmoji(string value, out string code)
    {
        code = string.Empty;

        if (value.Length < 4 || !char.IsSurrogatePair(value, 0))
            return false;

        var first = char.ConvertToUtf32(value, 0);
        if (!char.IsSurrogatePair(value, 2))
            return false;

        var second = char.ConvertToUtf32(value, 2);
        const int regionalIndicatorBase = 0x1F1E6;

        if (first < regionalIndicatorBase ||
            first > regionalIndicatorBase + 25 ||
            second < regionalIndicatorBase ||
            second > regionalIndicatorBase + 25)
        {
            return false;
        }

        code = string.Concat(
            (char)('A' + first - regionalIndicatorBase),
            (char)('A' + second - regionalIndicatorBase));
        return true;
    }

    private static Border FlagFrame(Control child)
    {
        return new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            ClipToBounds = true,
            Background = Brush.Parse("#202844"),
            BorderBrush = Brush.Parse("#364265"),
            BorderThickness = new Thickness(1),
            Child = child
        };
    }

    private static Border HorizontalFlag(string top, string middle, string bottom)
    {
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("*,*,*")
        };

        grid.Children.Add(new Border { Background = Brush.Parse(top) });
        grid.Children.Add(new Border { Background = Brush.Parse(middle), [Grid.RowProperty] = 1 });
        grid.Children.Add(new Border { Background = Brush.Parse(bottom), [Grid.RowProperty] = 2 });

        return FlagFrame(grid);
    }

    private static Border VerticalFlag(string left, string middle, string right)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*")
        };

        grid.Children.Add(new Border { Background = Brush.Parse(left) });
        grid.Children.Add(new Border { Background = Brush.Parse(middle), [Grid.ColumnProperty] = 1 });
        grid.Children.Add(new Border { Background = Brush.Parse(right), [Grid.ColumnProperty] = 2 });

        return FlagFrame(grid);
    }

    private static Border JapanFlag()
    {
        var grid = new Grid { Background = Brushes.White };
        grid.Children.Add(new Ellipse
        {
            Width = 13,
            Height = 13,
            Fill = Brush.Parse("#BC002D"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        });

        return FlagFrame(grid);
    }

    private static Border CanadaFlag()
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,1.35*,*")
        };

        grid.Children.Add(new Border { Background = Brush.Parse("#D80621") });
        grid.Children.Add(new Border { Background = Brushes.White, [Grid.ColumnProperty] = 1 });
        grid.Children.Add(new Border { Background = Brush.Parse("#D80621"), [Grid.ColumnProperty] = 2 });
        grid.Children.Add(new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = Brush.Parse("#D80621"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            [Grid.ColumnProperty] = 1
        });

        return FlagFrame(grid);
    }

    private static Border UsFlag()
    {
        var grid = new Grid
        {
            RowDefinitions = new RowDefinitions("*,*,*,*,*,*,*"),
            Background = Brushes.White
        };

        for (var i = 0; i < 7; i += 2)
        {
            grid.Children.Add(new Border
            {
                Background = Brush.Parse("#B22234"),
                [Grid.RowProperty] = i
            });
        }

        grid.Children.Add(new Border
        {
            Width = 15,
            Height = 16,
            Background = Brush.Parse("#3C3B6E"),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        });

        return FlagFrame(grid);
    }

    private static Border UnitedKingdomFlag()
    {
        var canvas = new Canvas { Background = Brush.Parse("#012169") };

        canvas.Children.Add(new Line { StartPoint = new Point(-3, 0), EndPoint = new Point(35, 32), Stroke = Brushes.White, StrokeThickness = 7 });
        canvas.Children.Add(new Line { StartPoint = new Point(35, 0), EndPoint = new Point(-3, 32), Stroke = Brushes.White, StrokeThickness = 7 });
        canvas.Children.Add(new Line { StartPoint = new Point(-3, 0), EndPoint = new Point(35, 32), Stroke = Brush.Parse("#C8102E"), StrokeThickness = 3 });
        canvas.Children.Add(new Line { StartPoint = new Point(35, 0), EndPoint = new Point(-3, 32), Stroke = Brush.Parse("#C8102E"), StrokeThickness = 3 });
        canvas.Children.Add(new Line { StartPoint = new Point(16, 0), EndPoint = new Point(16, 32), Stroke = Brushes.White, StrokeThickness = 9 });
        canvas.Children.Add(new Line { StartPoint = new Point(0, 16), EndPoint = new Point(32, 16), Stroke = Brushes.White, StrokeThickness = 9 });
        canvas.Children.Add(new Line { StartPoint = new Point(16, 0), EndPoint = new Point(16, 32), Stroke = Brush.Parse("#C8102E"), StrokeThickness = 5 });
        canvas.Children.Add(new Line { StartPoint = new Point(0, 16), EndPoint = new Point(32, 16), Stroke = Brush.Parse("#C8102E"), StrokeThickness = 5 });

        return FlagFrame(canvas);
    }

    private static Border GlobeFallback()
    {
        var canvas = new Canvas
        {
            Width = 32,
            Height = 32,
            Background = Brush.Parse("#151B2F")
        };

        var stroke = Brush.Parse("#EEF2FF");

        canvas.Children.Add(new Ellipse
        {
            Width = 20,
            Height = 20,
            Stroke = stroke,
            StrokeThickness = 1.7,
            [Canvas.LeftProperty] = 6.0,
            [Canvas.TopProperty] = 6.0
        });

        canvas.Children.Add(new Line { StartPoint = new Point(6, 16), EndPoint = new Point(26, 16), Stroke = stroke, StrokeThickness = 1.4 });
        canvas.Children.Add(new Line { StartPoint = new Point(16, 6), EndPoint = new Point(16, 26), Stroke = stroke, StrokeThickness = 1.4 });
        canvas.Children.Add(new Ellipse
        {
            Width = 10,
            Height = 20,
            Stroke = stroke,
            StrokeThickness = 1.2,
            [Canvas.LeftProperty] = 11.0,
            [Canvas.TopProperty] = 6.0
        });

        return FlagFrame(canvas);
    }
}

public sealed class ModeSwitchBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var (mode, target) = ParseParameter(parameter);
        var selectedMode = value?.ToString() ?? string.Empty;
        var isActive = string.Equals(selectedMode, mode, StringComparison.OrdinalIgnoreCase);

        return target switch
        {
            "Border" => Brush.Parse(isActive ? "#8E83FF" : "#2A3D70"),
            "Foreground" => Brush.Parse(isActive ? "#FFFFFF" : "#C8D2F2"),
            _ => isActive
                ? new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                    GradientStops =
                    [
                        new GradientStop(Color.Parse("#8B55FF"), 0),
                        new GradientStop(Color.Parse("#4E75FF"), 1)
                    ]
                }
                : Brush.Parse("#0F1526")
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Avalonia.Data.BindingOperations.DoNothing;

    private static (string Mode, string Target) ParseParameter(object? parameter)
    {
        var raw = parameter?.ToString() ?? "Proxy:Background";
        var parts = raw.Split(':', 2, StringSplitOptions.TrimEntries);

        return parts.Length == 2
            ? (parts[0], parts[1])
            : (raw, "Background");
    }
}
