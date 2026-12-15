using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace WikarIsland.Controls;

/// <summary>
/// Символы «из Матрицы» за ядром Капсуля, пока Капсулка говорит. Три вида (выбор в настройках):
/// «rain» — зелёный дождь как в фильме, «rain-core» — тот же дождь в голубом цвете ядра,
/// «ring» — кольца символов, бегущие вокруг ядра; «off» — выключено.
/// Сила (яркость, скорость, число столбцов) — от громкости голоса; когда она замолкает, символы плавно гаснут.
/// Кадр двигает окно ядра (<see cref="Tick"/>), своего таймера нет. Символы заранее собраны в кэш по уровням яркости.
/// </summary>
public sealed class MatrixOverlay : FrameworkElement
{
    private const string Glyphs = "ｱｲｳｴｵｶｷｸｹｺｻｼｽｾｿﾀﾁﾂﾃﾄﾅﾆﾇﾈﾉﾊﾋﾌﾍﾎﾏﾐﾑﾒﾓﾔﾕﾖﾗﾘﾙﾚﾛﾜﾝ0123456789Z:.=*+-<>¦|";
    private const int Levels = 8;   // уровни яркости в кэше
    private const int Trail = 16;   // длина хвоста столбца

    private static readonly Color MatrixGreen = Color.FromRgb(0x3C, 0xFF, 0x6A);
    private static readonly Color MatrixHead = Color.FromRgb(0xD8, 0xFF, 0xE0);
    private static readonly Color CoreCyan = Color.FromRgb(0x5E, 0xE6, 0xFF);
    private static readonly Color CoreHead = Color.FromRgb(0xE6, 0xFB, 0xFF);

    private readonly Random _rng = new();
    private readonly List<Column> _columns = new();
    private readonly Dictionary<(char, int, bool), FormattedText> _cache = new();
    private readonly Typeface _face = new(new FontFamily("MS Gothic, Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private string _mode = "rain";
    private double _strength;     // 0..1, сглаженная сила эффекта
    private double _ringAngle;
    private char[] _ring = Array.Empty<char>();
    private double _cell = 16;
    private Size _laidOut;
    private DateTime _last = DateTime.Now;
    private double _dpi = 1;

    private sealed class Column
    {
        public double Y;          // голова, в клетках
        public double Speed;      // клеток в секунду
        public char[] Chars = Array.Empty<char>();
        public bool Active;
    }

    public MatrixOverlay()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
    }

    /// <summary>rain / rain-core / ring / off.</summary>
    public string Mode
    {
        get => _mode;
        set
        {
            if (_mode == value) return;
            _mode = value;
            _cache.Clear();
            InvalidateVisual();
        }
    }

    /// <summary>Один кадр: <paramref name="speaking"/> — Капсулка сейчас говорит, <paramref name="level"/> — громкость 0..1.</summary>
    public void Tick(bool speaking, double level)
    {
        DateTime now = DateTime.Now;
        double dt = Math.Clamp((now - _last).TotalSeconds, 0, 0.1);
        _last = now;

        // во время ответа — не ниже 0.35, чтобы символы были видны и при тихом голосе; потом гаснет за ~1.5 с
        double target = speaking && _mode != "off" ? Math.Clamp(0.35 + level * 1.4, 0, 1) : 0;
        double k = target > _strength ? 6 : 0.7;
        _strength += (target - _strength) * Math.Min(1, k * dt);
        if (_strength < 0.01 && target == 0)
        {
            if (_strength > 0 || _columns.Count > 0)
            {
                _strength = 0;
                foreach (Column c in _columns) c.Active = false;
                InvalidateVisual();
            }
            return;
        }

        EnsureLayout();
        if (_mode == "ring")
        {
            _ringAngle += dt * (0.25 + _strength * 0.9);
            if (_rng.NextDouble() < 0.5 && _ring.Length > 0) _ring[_rng.Next(_ring.Length)] = RandomGlyph();
        }
        else
        {
            double rows = ActualHeight / _cell;
            foreach (Column c in _columns)
            {
                if (!c.Active)
                {
                    // чем громче, тем больше столбцов запускается
                    if (speaking && _rng.NextDouble() < dt * (0.15 + _strength * 1.6)) Restart(c);
                    continue;
                }
                c.Y += c.Speed * (0.55 + _strength) * dt;
                if (_rng.NextDouble() < dt * 6) c.Chars[_rng.Next(c.Chars.Length)] = RandomGlyph();
                if (c.Y - Trail > rows) c.Active = false;
            }
        }
        InvalidateVisual();
    }

    private void Restart(Column c)
    {
        c.Active = true;
        c.Y = -_rng.Next(0, 6);
        c.Speed = 9 + _rng.NextDouble() * 14;
        for (int i = 0; i < c.Chars.Length; i++) c.Chars[i] = RandomGlyph();
    }

    private char RandomGlyph() => Glyphs[_rng.Next(Glyphs.Length)];

    private void EnsureLayout()
    {
        var size = new Size(ActualWidth, ActualHeight);
        if (size == _laidOut || size.Width < 10 || size.Height < 10) return;
        _laidOut = size;
        _dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        _cell = Math.Clamp(Math.Min(size.Width, size.Height) / 34, 12, 22);
        _cache.Clear();

        int count = (int)(size.Width / _cell);
        while (_columns.Count < count) _columns.Add(new Column { Chars = new char[Trail] });
        if (_columns.Count > count) _columns.RemoveRange(count, _columns.Count - count);

        int ringCount = (int)(Math.PI * Math.Min(size.Width, size.Height) * 0.72 / _cell);
        _ring = new char[Math.Max(12, ringCount)];
        for (int i = 0; i < _ring.Length; i++) _ring[i] = RandomGlyph();
    }

    private FormattedText Glyph(char ch, int level, bool head)
    {
        if (_cache.TryGetValue((ch, level, head), out FormattedText? ft)) return ft;
        bool green = _mode == "rain";
        Color baseColor = head ? (green ? MatrixHead : CoreHead) : (green ? MatrixGreen : CoreCyan);
        byte alpha = (byte)(255 * (level + 1) / Levels);
        var brush = new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B));
        brush.Freeze();
        ft = new FormattedText(ch.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _face, _cell * 0.85, brush, _dpi);
        _cache[(ch, level, head)] = ft;
        return ft;
    }

    private int LevelOf(double brightness) => Math.Clamp((int)(brightness * _strength * Levels), 0, Levels - 1);

    protected override void OnRender(DrawingContext dc)
    {
        if (_strength <= 0.01 || _mode == "off" || ActualWidth < 10) return;

        if (_mode == "ring")
        {
            RenderRing(dc);
            return;
        }

        double cx = ActualWidth / 2, cy = ActualHeight / 2;
        double clearR = Math.Min(ActualWidth, ActualHeight) * 0.2; // центр не засыпаем, чтобы ядро было видно
        for (int x = 0; x < _columns.Count; x++)
        {
            Column c = _columns[x];
            if (!c.Active) continue;
            double px = x * _cell + _cell * 0.1;
            int head = (int)c.Y;
            for (int i = 0; i < Trail; i++)
            {
                int row = head - i;
                if (row < 0) continue;
                double py = row * _cell;
                if (py > ActualHeight) continue;
                double fade = 1 - (double)i / Trail;
                double dx = px - cx, dy = py - cy;
                if (dx * dx + dy * dy < clearR * clearR) fade *= 0.25;
                int level = LevelOf(fade);
                if (level == 0 && i > 0) continue;
                dc.DrawText(Glyph(c.Chars[i % c.Chars.Length], level, i == 0), new Point(px, py));
            }
        }
    }

    private void RenderRing(DrawingContext dc)
    {
        double cx = ActualWidth / 2, cy = ActualHeight / 2;
        double baseR = Math.Min(ActualWidth, ActualHeight) * 0.36;
        int n = _ring.Length;
        // два кольца навстречу друг другу; внешнее чуть «дышит» от громкости
        for (int ring = 0; ring < 2; ring++)
        {
            double r = ring == 0 ? baseR * (1 + _strength * 0.06) : baseR * 0.82;
            double dir = ring == 0 ? 1 : -1.4;
            int count = ring == 0 ? n : (int)(n * 0.8);
            for (int i = 0; i < count; i++)
            {
                double a = _ringAngle * dir + i * Math.PI * 2 / count;
                // бегущая волна яркости по кругу — как строка кода, которая печатается
                double wave = 0.5 + 0.5 * Math.Sin(a * 3 - _ringAngle * 5 + ring);
                int level = LevelOf(0.25 + wave * 0.75);
                char ch = _ring[(i + ring * 7) % n];
                FormattedText ft = Glyph(ch, level, wave > 0.97);
                double x = cx + Math.Cos(a) * r, y = cy + Math.Sin(a) * r;
                dc.PushTransform(new RotateTransform(a * 180 / Math.PI + 90, x, y));
                dc.DrawText(ft, new Point(x - ft.Width / 2, y - ft.Height / 2));
                dc.Pop();
            }
        }
    }
}
