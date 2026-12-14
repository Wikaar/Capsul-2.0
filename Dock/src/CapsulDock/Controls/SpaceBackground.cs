using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CapsulDock.Services;

namespace CapsulDock.Controls;

/// <summary>
/// Ночное небо за ядром Капсуля: тёмный градиент с еле заметным Млечным Путём, мерцающие звёзды
/// (у части — светящийся ореол) и изредка, раз в 20–60 с, пролетающая комета с длинным хвостом.
/// Небо — неподвижный слой, растрируется один раз (BitmapCache); ~30 кадров в секунду рисуются только
/// звёзды и комета. <see cref="Paused"/> останавливает таймер целиком (монитор закрыт игрой — ноль работы).
/// </summary>
public sealed class SpaceBackground : Grid
{
    private readonly StarField _stars = new();

    public SpaceBackground()
    {
        IsHitTestVisible = false;
        Children.Add(new NightSkyLayer { CacheMode = new BitmapCache() });
        Children.Add(_stars);
    }

    /// <summary>Пауза анимации: кадры не рисуются, таймер стоит.</summary>
    public bool Paused
    {
        get => _stars.Paused;
        set => _stars.Paused = value;
    }
}

/// <summary>Неподвижное небо: градиент и Млечный Путь. Перерисовывается только при смене размера.</summary>
internal sealed class NightSkyLayer : FrameworkElement
{
    public NightSkyLayer() => IsHitTestVisible = false;

    protected override void OnRender(DrawingContext dc)
    {
        Size s = RenderSize;
        if (s.Width < 1 || s.Height < 1) return;
        var sky = new LinearGradientBrush(Color.FromRgb(0x02, 0x04, 0x0C), Color.FromRgb(0x06, 0x10, 0x2A), 90);
        sky.GradientStops.Insert(1, new GradientStop(Color.FromRgb(0x03, 0x08, 0x1A), 0.6));
        sky.Freeze();
        dc.DrawRectangle(sky, null, new Rect(s));

        // Млечный Путь: мягкая диагональная полоса, несколько наложенных вытянутых пятен
        var rnd = new Random(11);
        double diag = Math.Sqrt(s.Width * s.Width + s.Height * s.Height);
        dc.PushTransform(new RotateTransform(-28, s.Width / 2, s.Height / 2));
        for (int i = 0; i < 9; i++)
        {
            double x = s.Width / 2 + (i - 4) * diag * 0.11 + (rnd.NextDouble() - 0.5) * diag * 0.04;
            double y = s.Height / 2 + (rnd.NextDouble() - 0.5) * s.Height * 0.06;
            byte a = (byte)(10 + rnd.Next(10));
            var band = new RadialGradientBrush(Color.FromArgb(a, 0x7A, 0x9C, 0xD8), Color.FromArgb(0, 0x3A, 0x5C, 0xA8));
            band.Freeze();
            dc.DrawEllipse(band, null, new Point(x, y), diag * 0.14, s.Height * (0.10 + rnd.NextDouble() * 0.05));
        }
        dc.Pop();
    }
}

/// <summary>Звёзды и комета — единственное, что анимируется.</summary>
internal sealed class StarField : FrameworkElement
{
    private const int StarCount = 260;
    private const int Levels = 16;

    private readonly struct Star
    {
        public Star(double x, double y, double r, double phase, double speed, double baseA, bool halo)
        { X = x; Y = y; R = r; Phase = phase; Speed = speed; BaseA = baseA; Halo = halo; }
        public readonly double X, Y, R, Phase, Speed, BaseA;
        public readonly bool Halo;
    }

    private readonly Star[] _stars = new Star[StarCount];
    private readonly Random _rnd = new(7);
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly DateTime _start = DateTime.UtcNow;
    private readonly SolidColorBrush[] _starBrushes = new SolidColorBrush[Levels];
    private readonly RadialGradientBrush[] _haloBrushes = new RadialGradientBrush[Levels];
    private bool _paused;

    // комета: старт, направление, длительность, время начала
    private Point _cometFrom;
    private Vector _cometDir;
    private double _cometAt = -1, _cometFlight, _cometTail, _nextComet;

    public StarField()
    {
        IsHitTestVisible = false;
        for (int i = 0; i < StarCount; i++)
        {
            double r = _rnd.NextDouble();
            _stars[i] = new Star(_rnd.NextDouble(), _rnd.NextDouble(),
                0.5 + r * r * 1.7, _rnd.NextDouble() * Math.PI * 2, 0.3 + _rnd.NextDouble() * 1.6,
                0.35 + _rnd.NextDouble() * 0.65, _rnd.NextDouble() < 0.15);
        }
        for (int i = 0; i < Levels; i++)
        {
            byte a = (byte)(40 + 215 * i / (Levels - 1));
            var b = new SolidColorBrush(Color.FromArgb(a, 225, 240, 255));
            b.Freeze();
            _starBrushes[i] = b;
            var h = new RadialGradientBrush(Color.FromArgb((byte)(a / 3), 150, 205, 255), Color.FromArgb(0, 90, 160, 255));
            h.Freeze();
            _haloBrushes[i] = h;
        }
        _nextComet = 5 + _rnd.NextDouble() * 5; // первая — через 5–10 с после показа
        _timer.Tick += (_, _) => InvalidateVisual();
        Loaded += (_, _) => { if (!_paused) _timer.Start(); };
        Unloaded += (_, _) => _timer.Stop();
    }

    /// <summary>Пауза анимации: кадры не рисуются, таймер стоит.</summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            if (value) _timer.Stop();
            else if (IsLoaded) _timer.Start();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        Size s = RenderSize;
        if (s.Width < 1 || s.Height < 1) return;
        double t = (DateTime.UtcNow - _start).TotalSeconds;

        foreach (Star st in _stars)
        {
            double tw = _paused ? 0.75 : 0.5 + 0.5 * Math.Sin(t * st.Speed + st.Phase);
            int idx = Math.Clamp((int)(st.BaseA * tw * (Levels - 1)), 0, Levels - 1);
            var p = new Point(st.X * s.Width, st.Y * s.Height);
            if (st.Halo) dc.DrawEllipse(_haloBrushes[idx], null, p, st.R * 6, st.R * 6);
            dc.DrawEllipse(_starBrushes[idx], null, p, st.R, st.R);
        }

        if (!_paused) DrawComet(dc, s, t);
    }

    private void DrawComet(DrawingContext dc, Size s, double t)
    {
        if (_cometAt < 0 && t >= _nextComet)
        {
            _cometAt = t;
            _cometFlight = 2.5 + _rnd.NextDouble() * 1.5;
            _cometTail = 180 + _rnd.NextDouble() * 140;
            bool fromLeft = _rnd.Next(2) == 0;
            _cometFrom = new Point(s.Width * (fromLeft ? -0.05 : 1.05), s.Height * (0.05 + _rnd.NextDouble() * 0.35));
            double ang = (fromLeft ? 0.35 : Math.PI - 0.35) + (_rnd.NextDouble() - 0.5) * 0.3;
            _cometDir = new Vector(Math.Cos(ang), Math.Sin(ang));
        }
        if (_cometAt < 0) return;
        double k = (t - _cometAt) / _cometFlight;
        if (k >= 1)
        {
            _cometAt = -1;
            _nextComet = t + BrainMotion.NextCometDelay(_rnd);
            return;
        }
        double fade = Math.Min(1, Math.Min(k, 1 - k) * 6); // плавно появляется и гаснет
        Point head = _cometFrom + _cometDir * (s.Width * 0.75 * k);
        Point tail = head - _cometDir * _cometTail;
        byte a = (byte)(235 * fade);
        // хвост: широкая мягкая полоса и яркая сердцевина
        var soft = new LinearGradientBrush(Color.FromArgb(0, 120, 190, 255), Color.FromArgb((byte)(a * 0.35), 160, 215, 255), 0)
        { MappingMode = BrushMappingMode.Absolute, StartPoint = tail, EndPoint = head };
        var core = new LinearGradientBrush(Color.FromArgb(0, 200, 235, 255), Color.FromArgb(a, 240, 250, 255), 0)
        { MappingMode = BrushMappingMode.Absolute, StartPoint = tail, EndPoint = head };
        dc.DrawLine(new Pen(soft, 6) { EndLineCap = PenLineCap.Round }, tail, head);
        dc.DrawLine(new Pen(core, 1.6) { EndLineCap = PenLineCap.Round }, tail, head);
        var glow = new RadialGradientBrush(Color.FromArgb((byte)(a * 0.6), 190, 230, 255), Color.FromArgb(0, 120, 190, 255));
        dc.DrawEllipse(glow, null, head, 12, 12);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(a, 250, 253, 255)), null, head, 2.2, 2.2);
    }
}
