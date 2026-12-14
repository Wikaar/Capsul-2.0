using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Capsule.Neural;

/// <summary>Shared surface for the assistant and the floating Windows shelf.</summary>
public static class GlassSurface
{
    public const int DefaultTransparency = 22;
    public const int MaxTransparency = 42;

    public static void Apply(Border surface, int transparency, bool shelf, bool unlocked = false)
    {
        if (SystemParameters.HighContrast)
        {
            surface.Background = SystemColors.WindowBrush;
            surface.BorderBrush = unlocked ? SystemColors.HighlightBrush : SystemColors.WindowTextBrush;
            return;
        }

        double amount = Math.Clamp(transparency, 0, MaxTransparency) / 100d;
        Color Tone(double factor, byte r, byte g, byte b) =>
            Color.FromArgb((byte)Math.Round(255 * (1 - factor * amount)), r, g, b);
        var tint = SystemParameters.WindowGlassColor;
        var body = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, shelf ? .3 : .8),
            GradientStops =
            {
                new(Tone(.9, 21, 49, 80), 0),
                new(Tone(.65, 10, 22, 46), .32),
                new(Tone(.74, 15, 23, 49), .6),
                new(Tone(1, (byte)(29 + tint.R / 12), (byte)(30 + tint.G / 16), (byte)(61 + tint.B / 11)), 1)
            }
        };
        var edge = new LinearGradientBrush
        {
            StartPoint = new Point(.12, 0), EndPoint = new Point(.72, 1),
            GradientStops =
            {
                new(Color.FromArgb(190, 163, 230, 255), 0),
                new(Color.FromArgb(75, 109, 141, 207), .38),
                new(Color.FromArgb(140, 180, 160, 255), 1)
            }
        };
        body.Freeze();
        edge.Freeze();
        surface.Background = body;
        surface.BorderBrush = unlocked ? Brushes.Cyan : edge;
    }
}
