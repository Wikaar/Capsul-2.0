using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace Capsule.Neural;

/// <summary>
/// Native WPF procedural renderer for the Capsul Neural Core.
/// No bitmap, GIF, external 3D engine, WebView, or network dependency.
/// Add this file to the existing WPF project and host it as a FrameworkElement.
/// </summary>
public sealed class NeuralCoreControl : FrameworkElement, IDisposable
{
    private const int ParticleCount = 520;
    private const double Tau = Math.PI * 2.0;
    private readonly Particle[] _particles = new Particle[ParticleCount];
    private readonly List<(int A, int B)> _links = new(ParticleCount * 3);
    private readonly DateTime _started = DateTime.UtcNow;
    private bool _subscribed;
    private bool _disposed;
    private readonly Point[] _projected = new Point[ParticleCount];
    private readonly double[] _depths = new double[ParticleCount];
    private long _lastFrame;
    public bool Compact { get; set; }
    private double _audio;
    private double _bass;
    private double _mid;
    private double _high;
    private double _stateEnergy = 0.18;
    private Capsule.Core.AssistantState _state = Capsule.Core.AssistantState.Standby;
    private double _rotation;

    public NeuralCoreControl()
    {
        Focusable = false;
        IsHitTestVisible = false;
        SnapsToDevicePixels = false;
        ClipToBounds = true;
        BuildParticles();
        BuildLinks();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public Capsule.Core.AssistantState State => _state;

    /// <summary>Normalized output amplitude, 0..1. Safe to call from a non-UI thread.</summary>
    public void SetAudioLevel(float level)
    {
        double value = Math.Clamp(level, 0f, 1f);
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => SetAudioLevel((float)value));
            return;
        }
        _audio = value;
    }

    /// <summary>Optional low/mid/high energy bands, each normalized to 0..1.</summary>
    public void SetFrequencyBands(float bass, float mid, float high)
    {
        double b = Math.Clamp(bass, 0f, 1f);
        double m = Math.Clamp(mid, 0f, 1f);
        double h = Math.Clamp(high, 0f, 1f);
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => SetFrequencyBands((float)b, (float)m, (float)h));
            return;
        }
        _bass = b; _mid = m; _high = h;
    }

    public void SetState(Capsule.Core.AssistantState state)
    {
        if (!Dispatcher.CheckAccess())
        {
            _ = Dispatcher.BeginInvoke(() => SetState(state));
            return;
        }
        _state = state;
        InvalidateVisual();
    }

    private void BuildParticles()
    {
        // Fibonacci sphere: stable, even distribution without random clumping.
        double golden = Math.PI * (3.0 - Math.Sqrt(5.0));
        for (int i = 0; i < ParticleCount; i++)
        {
            double y = 1.0 - (i / (double)(ParticleCount - 1)) * 2.0;
            double radius = Math.Sqrt(Math.Max(0, 1.0 - y * y));
            double theta = golden * i;
            _particles[i] = new Particle(
                Math.Cos(theta) * radius,
                y,
                Math.Sin(theta) * radius,
                0.55 + ((i * 37) % 43) / 100.0,
                0.65 + ((i * 19) % 31) / 100.0);
        }
    }

    private void BuildLinks()
    {
        // Neighbour links are computed once; only short projected links are drawn per frame.
        for (int i = 0; i < ParticleCount; i++)
        {
            int added = 0;
            for (int j = i + 1; j < ParticleCount && added < 5; j++)
            {
                double dx = _particles[i].X - _particles[j].X;
                double dy = _particles[i].Y - _particles[j].Y;
                double dz = _particles[i].Z - _particles[j].Z;
                if (dx * dx + dy * dy + dz * dz < 0.095)
                {
                    _links.Add((i, j));
                    added++;
                }
            }
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_subscribed || _disposed) return;
        CompositionTarget.Rendering += OnRendering;
        _subscribed = true;
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => StopRendering();

    private void StopRendering()
    {
        if (!_subscribed) return;
        CompositionTarget.Rendering -= OnRendering;
        _subscribed = false;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_disposed || !IsVisible || !SystemParameters.ClientAreaAnimation) return;
        long now = Environment.TickCount64;
        if (now - _lastFrame < (Compact ? 90 : 30)) return;
        _lastFrame = now;
        if (Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth, h = ActualHeight;
        if (w < 8 || h < 8) return;

        double t = (DateTime.UtcNow - _started).TotalSeconds;
        double targetEnergy = _state switch
        {
            Capsule.Core.AssistantState.Listening => 0.36,
            Capsule.Core.AssistantState.Thinking => 0.48,
            Capsule.Core.AssistantState.Speaking => 0.55 + _audio * 0.45,
            Capsule.Core.AssistantState.Error => 0.72,
            _ => 0.16
        };
        _stateEnergy += (targetEnergy - _stateEnergy) * 0.035;
        double speech = _state == Capsule.Core.AssistantState.Speaking ? Math.Max(_audio, _bass * 0.8) : _audio * 0.12;
        double pulse = 1.0 + speech * 0.17 + Math.Sin(t * 1.35) * 0.018;
        double baseRadius = Math.Min(w, h) * 0.38 * pulse;
        double cx = w * 0.5, cy = h * 0.48;
        _rotation = t * (_state == Capsule.Core.AssistantState.Thinking ? 0.31 : 0.12);

        var cyan = _state switch
        {
            Capsule.Core.AssistantState.Listening => Color.FromRgb(37, 235, 179),
            Capsule.Core.AssistantState.Thinking => Color.FromRgb(173, 131, 255),
            Capsule.Core.AssistantState.Speaking => Color.FromRgb(28, 163, 255),
            Capsule.Core.AssistantState.Approval => Color.FromRgb(255, 178, 67),
            Capsule.Core.AssistantState.Error => Color.FromRgb(255, 96, 116),
            _ => Color.FromRgb(0, 229, 255)
        };
        if (Compact)
        {
            double r = Math.Min(w, h) * .44;
            var glow = new RadialGradientBrush(new GradientStopCollection
            {
                new(Color.FromRgb(16, 29, 75), 0), new(Color.FromRgb(29, 82, 133), .49),
                new(cyan, .73), new(Colors.Transparent, 1)
            });
            dc.DrawEllipse(glow, null, new Point(cx, cy), r, r);
            var rim = new LinearGradientBrush(Colors.White, cyan, t * 70);
            dc.DrawEllipse(null, new Pen(rim, 1.4), new Point(cx, cy), r * .77, r * .77);
            dc.DrawEllipse(Brushes.White, null, new Point(cx + .77*r*Math.Cos(t), cy + .77*r*Math.Sin(t)), 1.6, 1.6);
            return;
        }
        var ice = Color.FromRgb(155, 238, 255);
        var blue = Color.FromRgb(28, 102, 255);
        var amber = Color.FromRgb(174, 145, 255);

        // Soft atmospheric halo and the luminous central nucleus.
        double haloAlpha = 0.12 + _stateEnergy * 0.055 + speech * 0.035;
        dc.DrawEllipse(new RadialGradientBrush(new GradientStopCollection
        {
            new GradientStop(Color.FromArgb((byte)(haloAlpha * 255), 35, 177, 255), 0.0),
            new GradientStop(Color.FromArgb(0, 15, 70, 180), 1.0)
        }), null,
            new Point(cx, cy), baseRadius * 1.55, baseRadius * 1.55);

        double coreR = baseRadius * (0.105 + speech * 0.035);
        // WPF has no 3-colour RadialGradientBrush constructor: the same three colours as evenly spaced stops (compile fix only).
        dc.DrawEllipse(new RadialGradientBrush(new GradientStopCollection
        {
            new GradientStop(Color.FromArgb(245, 220, 250, 255), 0.0),
            new GradientStop(Color.FromArgb(150, 42, 174, 255), 0.5),
            new GradientStop(Color.FromArgb(0, 0, 70, 180), 1.0),
        }), null,
            new Point(cx, cy), coreR * 2.6, coreR * 2.6);
        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(230, 160, 238, 255)), null,
            new Point(cx, cy), coreR * 0.34, coreR * 0.34);

        var projected = _projected;
        var depths = _depths;
        double cosY = Math.Cos(_rotation), sinY = Math.Sin(_rotation);
        double cosX = Math.Cos(0.23 + Math.Sin(t * 0.17) * 0.08);
        double sinX = Math.Sin(0.23 + Math.Sin(t * 0.17) * 0.08);

        for (int i = 0; i < ParticleCount; i++)
        {
            Particle p = _particles[i];
            double organic = Math.Sin(p.X * 5.2 + t * 0.72 + p.Z * 3.1)
                           + Math.Cos(p.Y * 4.7 - t * 0.58 + p.X * 2.4)
                           + Math.Sin(p.Z * 6.1 + t * 0.43);
            double wave = organic / 3.0;
            double radial = 1.0 + wave * (0.055 + _stateEnergy * 0.045)
                            + Math.Sin(t * 2.1 + i * 0.11) * 0.012
                            + speech * (0.025 + _mid * 0.025);
            double x = p.X * radial;
            double y = p.Y * radial;
            double z = p.Z * radial;

            double rx = x * cosY - z * sinY;
            double rz = x * sinY + z * cosY;
            double ry = y * cosX - rz * sinX;
            double depth = y * sinX + rz * cosX;
            double perspective = 1.0 / (1.0 - depth * 0.16);
            projected[i] = new Point(cx + rx * baseRadius * perspective,
                                     cy + ry * baseRadius * perspective);
            depths[i] = depth;
        }

        // Reuse a small palette across all connections within the frame.
        var connections = new Pen[2, 8];
        for (int band = 0; band < 8; band++)
        {
            for (int side = 0; side < 2; side++)
            {
                var shade = side == 0 ? cyan : amber;
                byte opacity = (byte)Math.Clamp(22 + band * 11 + speech * 32, 0, 180);
                var edge = new Pen(new SolidColorBrush(Color.FromArgb(opacity, shade.R, shade.G, shade.B)), .8 + _high * .3);
                edge.Freeze();
                connections[side, band] = edge;
            }
        }
        var flares = new[] { cyan, amber }.Select(c => new RadialGradientBrush(
            Color.FromArgb(180, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B))).ToArray();

        // Neural filaments: thin, restrained connections, brightest near the front hemisphere.
        foreach (var link in _links)
        {
            double depth = (depths[link.A] + depths[link.B]) * 0.5;
            if (depth < -0.15) continue;
            Point a = projected[link.A], b = projected[link.B];
            double dx = a.X - b.X, dy = a.Y - b.Y;
            if (dx * dx + dy * dy > baseRadius * baseRadius * 0.11) continue;
            int side = a.X + .42 * (a.Y - cy) > cx ? 1 : 0;
            dc.DrawLine(connections[side, Math.Clamp((int)((depth + .15) * 7), 0, 7)], a, b);
        }

        // Particles: front points glow brighter; a lavender accent suggests active data paths.
        for (int i = 0; i < ParticleCount; i++)
        {
            double depth = depths[i];
            double front = Math.Clamp((depth + 0.55) / 1.55, 0.18, 1.0);
            double twinkle = 0.86 + 0.14 * Math.Sin(t * (1.4 + _particles[i].Speed) + i * 0.71);
            double size = (1.05 + front * 1.45) * _particles[i].Size
                        * (1.0 + speech * (0.8 + _high * 0.7));
            bool warm = projected[i].X + .42 * (projected[i].Y - cy) > cx;
            Color c = depth > .8 ? ice : warm ? amber : cyan;
            if (i % 9 == 0 && depth > -.4)
            {
                double glowRadius = 9 + front * 9;
                dc.DrawEllipse(flares[warm ? 1 : 0], null, projected[i], glowRadius, glowRadius);
                c = Colors.White;
                size *= 1.35;
            }
            byte alpha = (byte)Math.Clamp((115 + front * 155) * twinkle, 20, 235);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)),
                           null, projected[i], size, size);
        }

        DrawFlowRibbons(dc, cx, cy, baseRadius, t, cyan, blue, amber, speech);

        // Three fine orbital arcs, deliberately asymmetric and never a closed mechanical ring.
        DrawOrbit(dc, cx, cy, baseRadius * 1.18, t * 0.18, 0.28, cyan, 0.35 + speech * 0.45);
        DrawOrbit(dc, cx, cy, baseRadius * 1.14, -t * 0.13, -0.42, amber, 0.18 + speech * 0.25);
        DrawOrbit(dc, cx, cy, baseRadius * 1.22, t * 0.09, 0.62, blue, 0.16 + _stateEnergy * 0.18);
    }

    private static void DrawFlowRibbons(DrawingContext dc, double cx, double cy, double r,
        double t, Color cyan, Color blue, Color amber, double speech)
    {
        for (int strand = 0; strand < 5; strand++)
        {
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                int count = 54;
                for (int i = 0; i < count; i++)
                {
                    double u = i / (double)(count - 1);
                    double angle = u * Tau * 1.25 + strand * 1.256 + t * (0.12 + strand * 0.009);
                    double envelope = Math.Sin(u * Math.PI);
                    double radius = r * (0.77 + 0.19 * Math.Sin(angle * 2.0 + t * 0.7 + strand)
                                         + 0.045 * Math.Sin(t * 1.8 + u * 13 + strand));
                    double x = cx + Math.Cos(angle) * radius;
                    double y = cy + Math.Sin(angle * 1.7 + strand) * r * 0.34 * envelope
                                  + Math.Sin(angle) * radius * 0.36;
                    if (i == 0) ctx.BeginFigure(new Point(x, y), false, false);
                    else ctx.LineTo(new Point(x, y), true, false);
                }
            }
            geometry.Freeze();
            Color color = strand == 4 ? amber : (strand % 2 == 0 ? cyan : blue);
            byte alpha = (byte)Math.Clamp(57 + speech * 65, 12, 105);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)),
                strand == 0 ? 1.15 : 0.65), geometry);
        }
    }

    private static void DrawOrbit(DrawingContext dc, double cx, double cy, double r,
        double rotation, double tilt, Color color, double intensity)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            const int segments = 72;
            for (int i = 0; i <= segments; i++)
            {
                double a = i / (double)segments * Tau * 0.78 + rotation;
                double x = Math.Cos(a) * r;
                double y = Math.Sin(a) * r * Math.Sin(tilt);
                double z = Math.Sin(a) * r * Math.Cos(tilt);
                double perspective = 1.0 / (1.0 - z / Math.Max(1, r) * 0.12);
                Point p = new(cx + x * perspective, cy + y * perspective);
                if (i == 0) ctx.BeginFigure(p, false, false);
                else ctx.LineTo(p, true, false);
            }
        }
        geometry.Freeze();
        byte alpha = (byte)Math.Clamp(intensity * 95, 8, 95);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)), 0.8), geometry);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopRendering();
        Loaded -= OnLoaded;
        Unloaded -= OnUnloaded;
    }

    private readonly record struct Particle(double X, double Y, double Z, double Size, double Speed);
}
