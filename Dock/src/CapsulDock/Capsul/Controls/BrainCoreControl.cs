using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CapsulDock.Services;

namespace WikarIsland.Controls;

/// <summary>
/// Ядро Капсуля — вращающийся светящийся мозг (ролик Assets\brain.mp4, сделан автором в KlingAI),
/// вокруг облако точек, линии от точек уходят к краю и внутрь мозга и едут вместе с его поворотом
/// (силуэт по кадрам — <see cref="BrainRim"/>). Чёрный фон ролика убирает <see cref="BrainVideoEffect"/>.
/// Точки движутся по фазе помощника (<see cref="BrainMotion"/>): ожидание — медленно плавают,
/// слушаю — замирают, мозг уходит в белое сияние, думаю — по линиям бегут искры, говорю — пульсируют
/// в такт голосу, отдельные точки с линиями вспыхивают красным (<see cref="BrainFlashes"/>), сбой — мозг краснеет.
/// Слои: линии и ореол (этот элемент) → ролик → точки и сияние (верхний слой). Набор команд тот же, что был у сферы.
/// </summary>
public sealed class BrainCoreControl : FrameworkElement, IDisposable
{
    private const int CloudCount = 150;
    private const int AlphaLevels = 24;
    /// <summary>Соотношение сторон ролика (720×648).</summary>
    private const double Aspect = 720.0 / 648.0;

    private static readonly Color Ice = Color.FromRgb(0xE8, 0xF6, 0xFF);
    private static readonly Color Light = Color.FromRgb(0xBF, 0xE6, 0xFF);
    private static readonly Color Blue = Color.FromRgb(0x5A, 0xB4, 0xFF);
    private static readonly Color Deep = Color.FromRgb(0x2A, 0x7B, 0xFF);
    private static readonly Color Red = Color.FromRgb(0xFF, 0x3B, 0x4B);

    private static readonly BrainRim? Rim = LoadRim();
    private static readonly CloudShape Shape = CloudShape.Build();

    private readonly BrainMotion _motion = new();
    private readonly BrainFlashes _flashes = new(CloudCount, new Random(7));
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly MediaElement _video;
    private readonly BrainVideoEffect? _effect;
    private readonly ScaleTransform _videoScale = new(1, 1);
    private readonly Overlay _top;
    private double _lastFrame, _now;
    private double _audio, _bass, _mid, _high;
    private double _errorMix, _thinkMix, _listenMix;
    private NeuralCoreState _state = NeuralCoreState.Standby;
    private bool _subscribed, _disposed, _paused, _videoReady;
    private readonly Point[] _cloud = new Point[CloudCount];
    private readonly Point[] _nodePx = new Point[Shape.Anchors.Length];

    // кадр: размеры сцены, считаются в OnRendering и общие для обоих слоёв
    private double _s, _cx, _cy, _breathe, _voice, _glow;

    public BrainCoreControl()
    {
        Focusable = false;
        IsHitTestVisible = false;
        ClipToBounds = false; // облако точек шире квадрата ядра на Капс-экране — не обрезаем

        _video = new MediaElement
        {
            LoadedBehavior = MediaState.Manual,
            UnloadedBehavior = MediaState.Manual,
            IsMuted = true,
            Volume = 0,
            Stretch = Stretch.Fill,
            StretchDirection = StretchDirection.Both,
            IsHitTestVisible = false,
            RenderTransform = _videoScale,
            RenderTransformOrigin = new Point(0.5, 0.5),
        };
        if (BrainVideoEffect.Available)
        {
            _effect = new BrainVideoEffect();
            _video.Effect = _effect;
        }
        _video.MediaOpened += (_, _) => _videoReady = true;
        _video.MediaEnded += (_, _) => { _video.Position = TimeSpan.Zero; if (!_paused) _video.Play(); };
        _video.MediaFailed += (_, _) => _videoReady = false;
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", "brain.mp4");
        if (File.Exists(path)) _video.Source = new Uri(path, UriKind.Absolute);

        _top = new Overlay(this);
        AddVisualChild(_video);
        AddVisualChild(_top);
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public NeuralCoreState State => _state;

    protected override int VisualChildrenCount => 2;

    protected override Visual GetVisualChild(int index) => index == 0 ? _video : _top;

    protected override Size MeasureOverride(Size availableSize)
    {
        // ролик меряем ровно под его место, а не по своему размеру 720×648: иначе WPF рисует его
        // крупнее отведённого прямоугольника и обрезает справа и снизу
        _video.Measure(VideoSize(availableSize));
        _top.Measure(availableSize);
        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Size v = VideoSize(finalSize);
        double cx = finalSize.Width / 2, cy = finalSize.Height / 2;
        _video.Measure(v);
        _video.Arrange(new Rect(cx - v.Width / 2, cy - v.Height / 2, v.Width, v.Height));
        _top.Arrange(new Rect(finalSize));
        return finalSize;
    }

    /// <summary>Размер ролика для места <paramref name="room"/> (бесконечное или пустое место — ноль).</summary>
    private static Size VideoSize(Size room)
    {
        double w = double.IsFinite(room.Width) ? room.Width : 0, h = double.IsFinite(room.Height) ? room.Height : 0;
        double s = Scale(w, h);
        return new Size(s * Aspect * 2, s * 2);
    }

    /// <summary>Половина высоты ролика в пикселях: мозг и облако точек целиком помещаются.</summary>
    private static double Scale(double w, double h) => Math.Max(0, Math.Min(w / (Aspect * 2.6), h / 2.9));

    /// <summary>Громкость голоса Капсулки 0..1. Можно звать не из потока окна.</summary>
    public void SetAudioLevel(float level)
    {
        double v = Math.Clamp(level, 0f, 1f);
        if (!Dispatcher.CheckAccess()) { _ = Dispatcher.BeginInvoke(() => SetAudioLevel((float)v)); return; }
        _audio = v;
    }

    /// <summary>Энергия полос: бас, середина, верх — каждая 0..1.</summary>
    public void SetFrequencyBands(float bass, float mid, float high)
    {
        double b = Math.Clamp(bass, 0f, 1f), m = Math.Clamp(mid, 0f, 1f), h = Math.Clamp(high, 0f, 1f);
        if (!Dispatcher.CheckAccess()) { _ = Dispatcher.BeginInvoke(() => SetFrequencyBands((float)b, (float)m, (float)h)); return; }
        _bass = b; _mid = m; _high = h;
    }

    public void SetState(NeuralCoreState state)
    {
        if (!Dispatcher.CheckAccess()) { _ = Dispatcher.BeginInvoke(() => SetState(state)); return; }
        _state = state;
    }

    /// <summary>Пауза: ни кадров, ни видео (окно свёрнуто, монитор закрыт игрой).</summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            _paused = value;
            if (value) StopRendering();
            else if (IsLoaded) OnLoaded(this, new RoutedEventArgs());
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_subscribed || _disposed || _paused) return;
        _lastFrame = _clock.Elapsed.TotalSeconds; // после паузы — без скачка времени
        CompositionTarget.Rendering += OnRendering;
        _subscribed = true;
        if (_video.Source != null) _video.Play();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => StopRendering();

    private void StopRendering()
    {
        if (!_subscribed) return;
        CompositionTarget.Rendering -= OnRendering;
        _subscribed = false;
        if (_video.Source != null) _video.Pause();
    }

    private static BrainPhase Phase(NeuralCoreState s) => s switch
    {
        NeuralCoreState.Listening => BrainPhase.Listening,
        NeuralCoreState.Thinking => BrainPhase.Thinking,
        NeuralCoreState.Speaking => BrainPhase.Speaking,
        NeuralCoreState.Error => BrainPhase.Error,
        _ => BrainPhase.Idle,
    };

    /// <summary>Шаг кадра: движение, вспышки, смешивание состояний, позиции точек и концов линий.</summary>
    private void OnRendering(object? sender, EventArgs e)
    {
        if (_disposed || !IsVisible) return;
        double w = ActualWidth, h = ActualHeight;
        if (w < 8 || h < 8) return;

        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastFrame, 0, BrainMotion.MaxStep);
        _lastFrame = now;
        _now = now;
        bool speaking = _state == NeuralCoreState.Speaking;
        _motion.Step(dt, Phase(_state), _audio, _bass, _high);
        _flashes.Step(dt, speaking, _audio);
        double k = Math.Exp(-8 * dt);
        _errorMix = Mix(_errorMix, _state == NeuralCoreState.Error, k);
        _thinkMix = Mix(_thinkMix, _state == NeuralCoreState.Thinking, k);
        _listenMix = Mix(_listenMix, _state == NeuralCoreState.Listening, Math.Exp(-7 * dt));

        _s = Scale(w, h);
        _cx = w * 0.5;
        _cy = h * 0.5;
        _voice = speaking ? _audio : 0;
        _breathe = 1 + Math.Sin(now * 0.8) * 0.008 + _voice * 0.035 + (speaking ? _bass * 0.02 : 0);
        _glow = _motion.Glow;
        _videoScale.ScaleX = _videoScale.ScaleY = _breathe;

        if (_effect != null)
        {
            double pulse = _listenMix * (0.85 + 0.15 * Math.Sin(now * 2.4));
            _effect.Tint = _errorMix;
            _effect.Whiten = pulse * 0.45;
            _effect.Gain = (0.6 + _glow * 0.4) * (1 + pulse * 0.55);
        }

        // облако: база + плавный хаос × размах + толчок от голоса наружу
        double s = _s, amp = _motion.Amplitude * s;
        for (int i = 0; i < CloudCount; i++)
        {
            Point b = Shape.Cloud[i];
            (double ox, double oy) = BrainMotion.Offset(i, _motion.Time);
            double len = Math.Sqrt(b.X * b.X + b.Y * b.Y) + 1e-6;
            double push = _voice * (0.07 + _mid * 0.06) * s * (0.5 + 0.5 * Math.Sin(i * 2.3 + now * 9));
            _cloud[i] = new Point(_cx + b.X * s * _breathe + ox * amp + b.X / len * push,
                                  _cy + b.Y * s * _breathe + oy * amp + b.Y / len * push);
        }

        // концы линий на мозге: по силуэту текущего кадра ролика (без данных — по эллипсу)
        double vt = _videoReady ? _video.Position.TotalSeconds : now;
        (double ccx, double ccy) = Rim?.Center(vt) ?? (0, 0);
        for (int i = 0; i < Shape.Anchors.Length; i++)
        {
            var a = Shape.Anchors[i];
            double r = (Rim?.Radius(vt, a.Angle) ?? 0.8) * a.Depth;
            _nodePx[i] = new Point(_cx + (ccx + Math.Cos(a.Angle) * r) * s * _breathe,
                                   _cy + (ccy + Math.Sin(a.Angle) * r) * s * _breathe);
        }

        InvalidateVisual();
        _top.InvalidateVisual();
    }

    private static double Mix(double v, bool on, double k) => (on ? 1 : 0) + (v - (on ? 1 : 0)) * k;

    /// <summary>Нижний слой: ореол и линии (под роликом).</summary>
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_s <= 0) return;
        double s = _s;
        bool red = _errorMix > 0.5;
        Color haloColor = Lerp(Deep, Red, _errorMix);
        double haloA = 0.10 + _glow * 0.16 + _voice * 0.12;
        dc.DrawEllipse(new RadialGradientBrush(
                Color.FromArgb((byte)(Math.Min(1, haloA) * 255), haloColor.R, haloColor.G, haloColor.B),
                Color.FromArgb(0, haloColor.R, haloColor.G, haloColor.B)),
            null, new Point(_cx, _cy), s * Aspect * 1.25 * _breathe, s * 1.15 * _breathe);

        Pen[] linePens = red ? RedLinePens : BlueLinePens;
        double lineGain = 0.55 + _glow * 0.45 + _voice * 0.3;
        for (int i = 0; i < Shape.Anchors.Length; i++)
        {
            int c = Shape.Anchors[i].Cloud;
            DrawLink(dc, linePens, _nodePx[i], _cloud[c], s * 1.5, lineGain * 0.9, _flashes[c]);
        }
        foreach ((int a, int b) in Shape.CloudLinks)
            DrawLink(dc, linePens, _cloud[a], _cloud[b], s * 0.7, lineGain * 0.7, Math.Max(_flashes[a], _flashes[b]));
    }

    /// <summary>Верхний слой: белое сияние «слушаю», узлы на мозге, искры «думаю», точки облака.</summary>
    private void RenderTop(DrawingContext dc)
    {
        if (_s <= 0) return;
        double s = _s, now = _now, glow = _glow;
        bool red = _errorMix > 0.5;

        if (_listenMix > 0.01)
        {
            double pl = _listenMix * (0.85 + 0.15 * Math.Sin(now * 2.4));
            (double ccx, double ccy) = Rim?.Center(_videoReady ? _video.Position.TotalSeconds : now) ?? (0, 0);
            var center = new Point(_cx + ccx * s * _breathe, _cy + ccy * s * _breathe);
            var white = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop(Color.FromArgb((byte)(255 * 0.30 * pl), 255, 255, 255), 0),
                    new GradientStop(Color.FromArgb((byte)(255 * 0.16 * pl), 230, 244, 255), 0.45),
                    new GradientStop(Color.FromArgb(0, 200, 230, 255), 1),
                },
            };
            dc.DrawEllipse(white, null, center, s * 1.25 * Aspect * _breathe, s * 1.25 * _breathe);
        }

        Brush[] dots = red ? RedDots : BlueDots;
        double nodeR = Math.Max(1, s * 0.011);
        for (int i = 0; i < _nodePx.Length; i += 2)
        {
            double tw = 0.55 + 0.45 * Math.Sin(now * 1.3 + i * 0.77);
            dc.DrawEllipse(dots[Level((0.35 + glow * 0.5) * tw)], null, _nodePx[i], nodeR, nodeR);
        }

        if (_thinkMix > 0.02)
        {
            double sparkR = Math.Max(1.2, s * 0.012);
            for (int i = 0; i < _nodePx.Length; i += 2)
            {
                int c = Shape.Anchors[i].Cloud;
                double p = Frac(now * 0.8 + c * 0.137);
                Point from = _nodePx[i], to = _cloud[c];
                var pos = new Point(from.X + (to.X - from.X) * p, from.Y + (to.Y - from.Y) * p);
                dc.DrawEllipse(IceDots[Level(_thinkMix * Math.Sin(p * Math.PI))], null, pos, sparkR, sparkR);
            }
        }

        double pr = Math.Max(1.1, s * 0.010);
        for (int i = 0; i < CloudCount; i++)
        {
            double size = pr * (0.8 + Shape.Size[i]) * (1 + _voice * 0.6);
            double tw = 0.7 + 0.3 * Math.Sin(now * (0.9 + Shape.Size[i]) + i * 0.71);
            double flick = 1 - _motion.Flicker * 0.55 * (0.5 + 0.5 * Math.Sin(now * 23 + i * 5.1));
            double alpha = Math.Clamp((0.55 + glow * 0.4) * tw * flick, 0.08, 1);
            double f = _flashes[i];
            if (i % 4 == 0)
                dc.DrawEllipse(red ? RedHalo : BlueHalo, null, _cloud[i], size * 4, size * 4);
            if (f > 0.02)
            {
                dc.PushOpacity(f);
                dc.DrawEllipse(FlashHalo, null, _cloud[i], size * 6, size * 6);
                dc.Pop();
            }
            Brush[] pointDots = f > 0.3 ? FlashDots : dots;
            dc.DrawEllipse(pointDots[Level(Math.Min(1, alpha + f * 0.5))], null, _cloud[i], size * (1 + f * 0.6), size * (1 + f * 0.6));
        }
    }

    private static void DrawLink(DrawingContext dc, Pen[] pens, Point a, Point b, double maxLen, double gain, double flash)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        double len = Math.Sqrt(dx * dx + dy * dy);
        double alpha = (1 - len / maxLen) * gain;
        if (flash > 0.02)
        {
            dc.DrawLine(FlashPens[Level(Math.Min(1, Math.Max(alpha, 0.25) * (1 + flash) * 0.6))], a, b);
            return;
        }
        if (alpha <= 0.03) return;
        dc.DrawLine(pens[Level(alpha * 0.6)], a, b);
    }

    private static int Level(double alpha) => (int)Math.Clamp(Math.Round(alpha * (AlphaLevels - 1)), 0, AlphaLevels - 1);

    private static double Frac(double v) => v - Math.Floor(v);

    private static Color Lerp(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    // заранее замороженные кисти и перья по уровням прозрачности — без выделений памяти на кадре
    private static readonly Pen[] BlueLinePens = Pens(Light, 0.8);
    private static readonly Pen[] RedLinePens = Pens(Red, 0.8);
    private static readonly Brush[] BlueDots = Brushes_(Ice);
    private static readonly Brush[] RedDots = Brushes_(Color.FromRgb(0xFF, 0xB0, 0xB8));
    private static readonly Brush[] IceDots = Brushes_(Colors.White);
    private static readonly Pen[] FlashPens = Pens(Red, 1.4);
    private static readonly Brush[] FlashDots = Brushes_(Color.FromRgb(0xFF, 0x74, 0x7D));
    private static readonly Brush FlashHalo = Halo(Red, 128);
    private static readonly Brush BlueHalo = Halo(Blue);
    private static readonly Brush RedHalo = Halo(Red);

    private static Pen[] Pens(Color c, double thickness)
    {
        var r = new Pen[AlphaLevels];
        for (int i = 0; i < AlphaLevels; i++)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(255 * i / (AlphaLevels - 1)), c.R, c.G, c.B));
            b.Freeze();
            var p = new Pen(b, thickness);
            p.Freeze();
            r[i] = p;
        }
        return r;
    }

    private static Brush[] Brushes_(Color c)
    {
        var r = new Brush[AlphaLevels];
        for (int i = 0; i < AlphaLevels; i++)
        {
            var b = new SolidColorBrush(Color.FromArgb((byte)(255 * i / (AlphaLevels - 1)), c.R, c.G, c.B));
            b.Freeze();
            r[i] = b;
        }
        return r;
    }

    private static Brush Halo(Color c, byte alpha = 70)
    {
        var b = new RadialGradientBrush(Color.FromArgb(alpha, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopRendering();
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
        _video.Close();
    }

    private static BrainRim? LoadRim()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Capsul.BrainRim.bin");
            if (stream == null) return null;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return BrainRim.Parse(ms.ToArray());
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Верхний слой ядра — рисует его <see cref="RenderTop"/>.</summary>
    private sealed class Overlay : FrameworkElement
    {
        private readonly BrainCoreControl _owner;

        public Overlay(BrainCoreControl owner)
        {
            _owner = owner;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc) => _owner.RenderTop(dc);
    }

    /// <summary>
    /// Облако точек вокруг мозга (в долях высоты ролика), концы линий на мозге — угол и глубина
    /// от края внутрь, связи между соседними точками. Всё детерминированно (фиксированный seed).
    /// </summary>
    private sealed class CloudShape
    {
        public Point[] Cloud = new Point[CloudCount];
        public double[] Size = new double[CloudCount];
        public (int Cloud, double Angle, double Depth)[] Anchors = Array.Empty<(int, double, double)>();
        public List<(int A, int B)> CloudLinks = new();

        public static CloudShape Build()
        {
            var shape = new CloudShape();
            var rng = new Random(20261207);
            for (int i = 0; i < CloudCount; i++)
            {
                double a = rng.NextDouble() * Math.PI * 2;
                double r = 0.95 + Math.Sqrt(rng.NextDouble()) * 0.6;
                shape.Cloud[i] = new Point(Math.Cos(a) * r * Aspect * 0.92, Math.Sin(a) * r * 0.98);
                shape.Size[i] = rng.NextDouble();
            }
            var anchors = new List<(int, double, double)>();
            for (int i = 0; i < CloudCount; i++)
            {
                Point p = shape.Cloud[i];
                double th = Math.Atan2(p.Y, p.X / Aspect);
                anchors.Add((i, th, 0.55 + rng.NextDouble() * 0.4));
                if (rng.NextDouble() < 0.6) anchors.Add((i, th + (rng.NextDouble() - 0.5) * 0.6, 0.5 + rng.NextDouble() * 0.45));
            }
            shape.Anchors = anchors.ToArray();
            for (int i = 0; i < CloudCount; i++)
            {
                (int c1, int c2) = NearestTwo(shape.Cloud, shape.Cloud[i], i);
                foreach (int c in new[] { c1, c2 })
                {
                    if (c < 0 || (c < i && Contains(shape.CloudLinks, c, i))) continue;
                    if (Dist(shape.Cloud[i], shape.Cloud[c]) < 0.5) shape.CloudLinks.Add((i, c));
                }
            }
            return shape;
        }

        private static bool Contains(List<(int A, int B)> links, int a, int b)
        {
            foreach (var l in links) if ((l.A == a && l.B == b) || (l.A == b && l.B == a)) return true;
            return false;
        }

        private static (int, int) NearestTwo(Point[] pts, Point p, int skip)
        {
            int b1 = -1, b2 = -1;
            double d1 = double.MaxValue, d2 = double.MaxValue;
            for (int i = 0; i < pts.Length; i++)
            {
                if (i == skip) continue;
                double d = Dist(pts[i], p);
                if (d < d1) { b2 = b1; d2 = d1; b1 = i; d1 = d; }
                else if (d < d2) { b2 = i; d2 = d; }
            }
            return (b1, b2);
        }

        private static double Dist(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    }
}

public enum NeuralCoreState
{
    Standby,
    Listening,
    Thinking,
    Speaking,
    Error
}
