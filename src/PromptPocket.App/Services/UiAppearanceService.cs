using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Application = System.Windows.Application;
using ColorConverter = System.Windows.Media.ColorConverter;
using SystemColors = System.Windows.SystemColors;
using Control = System.Windows.Controls.Control;

namespace PromptPocket.Services;

public static class UiAppearanceService
{
    private static readonly string Palette =
        "20242C 222833 263246 303642 344054 36404D 485364 4B5563 4D596B 586273 596579 627084 667386 68768A " +
        "8490A0 9299A5 939AA6 959CA7 9AA1AC B65C62 E3A326 E6E8ED E6EAF0 E7EAF0 E7EBF1 E8EBF0 E9EDF1 " +
        "E9EDF2 ECEEF2 EDF0F3 F0F3F7 F0F4FA F1F3F6 F3F6F9 F4F6F8 F6F7F9 FAFBFC FFFFFF";
    private static readonly ConditionalWeakTable<FrameworkElement, BaseFontSize> BaseFonts = new();

    public static void ApplyTheme(bool dark)
    {
        var resources = Application.Current.Resources;
        foreach (var hex in Palette.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var light = (Color)ColorConverter.ConvertFromString("#" + hex);
            resources["Brush" + hex] = new SolidColorBrush(dark ? DarkColor(hex, light) : light);
        }

        resources["OnAccentBrush"] = new SolidColorBrush(Colors.White);
        resources["DialogSurfaceBrush"] = new SolidColorBrush(dark
            ? Color.FromRgb(39, 51, 66) : Colors.White);
        resources["DialogOutlineBrush"] = new SolidColorBrush(dark
            ? Color.FromRgb(112, 130, 154) : Color.FromRgb(230, 234, 240));
        resources["SelectedTabBrush"] = new SolidColorBrush(dark
            ? Color.FromRgb(67, 86, 110) : Color.FromRgb(233, 237, 242));
        resources["UpdateBadgeBrush"] = new SolidColorBrush(dark
            ? Color.FromRgb(113, 177, 255) : Color.FromRgb(40, 103, 212));
        resources[SystemColors.WindowBrushKey] = resources["BrushFFFFFF"];
        resources[SystemColors.ControlBrushKey] = resources["BrushFAFBFC"];
        resources[SystemColors.WindowTextBrushKey] = resources["Brush303642"];
        resources[SystemColors.ControlTextBrushKey] = resources["Brush303642"];
        resources[SystemColors.HighlightBrushKey] = resources["Brush596579"];
        resources[SystemColors.HighlightTextBrushKey] = resources["OnAccentBrush"];
    }

    private static Color DarkColor(string hex, Color light) => hex switch
    {
        "FFFFFF" => Color.FromRgb(27, 35, 46),
        "FAFBFC" => Color.FromRgb(34, 44, 57),
        "E3A326" => Color.FromRgb(235, 185, 82),
        "B65C62" => Color.FromRgb(242, 139, 148),
        "596579" or "4D596B" or "68768A" => Color.FromRgb(83, 105, 139),
        _ when light.R >= 220 && light.G >= 220 && light.B >= 220 => Color.FromRgb(48, 60, 75),
        _ when light.R >= 125 && light.G >= 125 && light.B >= 125 => Color.FromRgb(163, 177, 196),
        _ => Color.FromRgb(224, 232, 242)
    };

    public static void ApplyFontSize(FrameworkElement root, double selectedSize)
    {
        var scale = selectedSize / 13.0;
        ApplyFontSizeRecursive(root, scale);
    }

    private static void ApplyFontSizeRecursive(DependencyObject item, double scale)
    {
        if (item is FrameworkElement element && (element is Control or TextBlock))
        {
            var fontProperty = element is Control ? Control.FontSizeProperty : TextBlock.FontSizeProperty;
            var source = DependencyPropertyHelper.GetValueSource(element, fontProperty).BaseValueSource;
            if (source is not (BaseValueSource.Default or BaseValueSource.Inherited))
            {
                var size = BaseFonts.GetValue(element, current =>
                    new BaseFontSize(current is Control control ? control.FontSize : ((TextBlock)current).FontSize)).Value;
                if (element is Control targetControl)
                {
                    targetControl.FontSize = Math.Clamp(size * scale, 10, 23);
                }
                else if (element is TextBlock targetText)
                {
                    targetText.FontSize = Math.Clamp(size * scale, 10, 23);
                }
            }
        }

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(item); index++)
        {
            ApplyFontSizeRecursive(VisualTreeHelper.GetChild(item, index), scale);
        }
    }

    private sealed record BaseFontSize(double Value);
}
