using System.Drawing;
using System.Drawing.Drawing2D;

namespace CapsulDock.Services;

/// <summary>Значок программы рисуется в коде: тёмная «полка» дока с тремя цветными значками.</summary>
internal static class TrayIcon
{
    public static Icon Create(int size = 32)
    {
        using var bmp = new Bitmap(size, size);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            float s = size / 32f;
            using GraphicsPath shelf = RoundedRect(new RectangleF(1 * s, 17 * s, 30 * s, 13 * s), 5 * s);
            using var fill = new SolidBrush(Color.FromArgb(235, 28, 28, 36));
            using var edge = new Pen(Color.FromArgb(170, 255, 255, 255), 1.1f * s);
            g.FillPath(fill, shelf);
            g.DrawPath(edge, shelf);
            Color[] colors = { Color.FromArgb(255, 94, 160, 255), Color.FromArgb(255, 167, 120, 255), Color.FromArgb(255, 255, 159, 67) };
            for (int i = 0; i < 3; i++)
            {
                float x = (4 + i * 9) * s, y = (i == 1 ? 5 : 9) * s, w = (i == 1 ? 9 : 7) * s;
                using GraphicsPath tile = RoundedRect(new RectangleF(x - (i == 1 ? 1 * s : 0), y, w, w), 2.2f * s);
                using var b = new SolidBrush(colors[i]);
                g.FillPath(b, tile);
            }
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
