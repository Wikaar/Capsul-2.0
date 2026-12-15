using System;
using System.Collections.Generic;

namespace CapsulDock.Services;

public readonly record struct Rect32(int Left, int Top, int Right, int Bottom)
{
    public long Area => (long)Math.Max(0, Right - Left) * Math.Max(0, Bottom - Top);
}

/// <summary>Окно верхнего уровня для проверки «монитор закрыт».</summary>
public readonly record struct WinInfo(Rect32 Rect, bool Visible, bool Minimized, bool Cloaked, bool IsOurs);

/// <summary>Закрыт ли монитор Капс-экрана чужим окном — чистая логика без WinAPI.</summary>
public static class CapsCoverage
{
    public const double Threshold = 0.95;

    /// <summary>
    /// true, если видимое, не свёрнутое, не скрытое (cloaked) чужое окно перекрывает
    /// не меньше 95% площади <paramref name="monitor"/>. Передавайте рабочую область
    /// монитора: развёрнутое окно занимает именно её, а не весь экран.
    /// </summary>
    public static bool IsCovered(Rect32 monitor, IEnumerable<WinInfo> windows)
    {
        long area = monitor.Area;
        if (area <= 0) return false;
        foreach (var w in windows)
        {
            if (!w.Visible || w.Minimized || w.Cloaked || w.IsOurs) continue;
            var r = w.Rect;
            var cut = new Rect32(Math.Max(r.Left, monitor.Left), Math.Max(r.Top, monitor.Top),
                                 Math.Min(r.Right, monitor.Right), Math.Min(r.Bottom, monitor.Bottom));
            if (cut.Area >= Threshold * area) return true;
        }
        return false;
    }
}
