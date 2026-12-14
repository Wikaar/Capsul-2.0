using System;
using System.Collections.Generic;

namespace CapsulDock.Services;

/// <summary>Прямоугольник (в единицах экрана WPF).</summary>
public readonly record struct Box(double X, double Y, double W, double H)
{
    public bool Contains(double x, double y) => x >= X && x < X + W && y >= Y && y < Y + H;
}

/// <summary>
/// Обзор окон (как Mission Control) и активные углы — чистая геометрия, проверяется тестами.
/// </summary>
public static class OverviewLayout
{
    /// <summary>
    /// Разложить окна плиткой в области: число столбцов подбирается так, чтобы миниатюры были как можно крупнее.
    /// aspects — ширина/высота каждого окна. Каждая плитка сохраняет пропорции окна и центрирована в своей ячейке;
    /// под подпись в ячейке оставляется labelHeight.
    /// </summary>
    public static List<Box> Arrange(IReadOnlyList<double> aspects, Box area, double gap = 24, double labelHeight = 28)
    {
        var result = new List<Box>();
        int n = aspects.Count;
        if (n == 0 || area.W <= 0 || area.H <= 0) return result;

        int bestCols = 1;
        double bestScore = -1;
        for (int cols = 1; cols <= n; cols++)
        {
            int rows = (int)Math.Ceiling(n / (double)cols);
            double cw = (area.W - gap * (cols + 1)) / cols;
            double ch = (area.H - gap * (rows + 1)) / rows - labelHeight;
            if (cw <= 10 || ch <= 10) continue;
            double total = 0, smallest = double.MaxValue;
            foreach (double a in aspects)
            {
                (double w, double h) = Fit(Math.Max(0.2, a), cw, ch);
                total += w * h;
                smallest = Math.Min(smallest, w * h);
            }
            // площадь всех миниатюр, но без совсем мелких
            double score = total + smallest * n * 0.5;
            if (score > bestScore)
            {
                bestScore = score;
                bestCols = cols;
            }
        }

        int c = bestCols;
        int r = (int)Math.Ceiling(n / (double)c);
        double cellW = (area.W - gap * (c + 1)) / c;
        double cellH = (area.H - gap * (r + 1)) / r;
        for (int i = 0; i < n; i++)
        {
            int row = i / c, col = i % c;
            // последний неполный ряд — по центру
            int inRow = row == r - 1 ? n - row * c : c;
            double rowShift = (c - inRow) * (cellW + gap) / 2;
            double x0 = area.X + gap + col * (cellW + gap) + rowShift;
            double y0 = area.Y + gap + row * (cellH + gap);
            (double w, double h) = Fit(Math.Max(0.2, aspects[i]), cellW, cellH - labelHeight);
            result.Add(new Box(x0 + (cellW - w) / 2, y0 + (cellH - labelHeight - h) / 2, w, h));
        }
        return result;
    }

    private static (double w, double h) Fit(double aspect, double maxW, double maxH)
    {
        double w = maxW, h = w / aspect;
        if (h > maxH)
        {
            h = maxH;
            w = h * aspect;
        }
        return (w, h);
    }

    /// <summary>Углы монитора: tl, tr, bl, br.</summary>
    public static readonly string[] Corners = { "tl", "tr", "bl", "br" };

    public static string CornerName(string corner) => corner switch
    {
        "tl" => "Левый верхний",
        "tr" => "Правый верхний",
        "bl" => "Левый нижний",
        _ => "Правый нижний",
    };

    /// <summary>В каком углу монитора курсор (в пределах size пикселей от угла) или null.</summary>
    public static string? CornerAt(int x, int y, int left, int top, int right, int bottom, int size = 3)
    {
        if (x < left || x >= right || y < top || y >= bottom) return null;
        bool l = x < left + size, r = x >= right - size, t = y < top + size, b = y >= bottom - size;
        if (t && l) return "tl";
        if (t && r) return "tr";
        if (b && l) return "bl";
        if (b && r) return "br";
        return null;
    }
}
