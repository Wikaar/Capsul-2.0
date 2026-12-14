using System;

namespace CapsulDock.Services;

/// <summary>Фаза ядра-мозга (то же, что состояние помощника, но без WPF — для тестов).</summary>
public enum BrainPhase
{
    Idle,
    Listening,
    Thinking,
    Speaking,
    Error,
}

/// <summary>
/// Движение точек вокруг мозга — чистая логика без WPF. Подвижность, размах, скорость и яркость
/// плавно (экспоненциально) подводятся к цели фазы, поэтому смена состояния не даёт скачков:
/// ожидание — медленный дрейф, слушаю/думаю — точки замирают за ~0,4 с, говорю — быстро и
/// широко, размах зависит от громкости голоса.
/// </summary>
public sealed class BrainMotion
{
    /// <summary>Шаг кадра не больше этого: после паузы точки не «улетают».</summary>
    public const double MaxStep = 0.1;

    public double Mobility { get; private set; } = 1;
    public double Amplitude { get; private set; } = 0.06;
    public double Speed { get; private set; } = 0.25;
    public double Glow { get; private set; } = 0.45;
    /// <summary>Мерцание точек от верхних частот голоса (0..1), только в «говорю».</summary>
    public double Flicker { get; private set; }
    /// <summary>Накопленная фаза шума — аргумент <see cref="Offset"/>.</summary>
    public double Time { get; private set; }

    public void Step(double dt, BrainPhase phase, double audio, double bass, double high)
    {
        if (double.IsNaN(dt) || dt <= 0) return;
        dt = Math.Min(dt, MaxStep);
        audio = Clamp01(audio);
        bass = Clamp01(bass);
        high = Clamp01(high);

        (double mobility, double amplitude, double speed, double glow) = phase switch
        {
            BrainPhase.Listening => (0.0, 0.06, 0.25, 0.85),
            BrainPhase.Thinking => (0.0, 0.06, 0.25, 0.7),
            BrainPhase.Speaking => (1.0, 0.03 + 0.14 * audio, 3.5, 0.55 + 0.45 * bass),
            BrainPhase.Error => (1.0, 0.06, 0.25, 1.0),
            _ => (1.0, 0.06, 0.25, 0.45),
        };

        Mobility = Approach(Mobility, mobility, 9, dt);
        Amplitude = Approach(Amplitude, amplitude, 8, dt);
        Speed = Approach(Speed, speed, 4, dt);
        Glow = Approach(Glow, glow, 6, dt);
        Flicker = Approach(Flicker, phase == BrainPhase.Speaking ? high : 0, 12, dt);
        Time += dt * Speed * Mobility;
    }

    /// <summary>
    /// Плавный хаос для точки <paramref name="seed"/>: сумма трёх синусов с частотами и фазами из seed.
    /// Результат по каждой оси в [-1, 1], без случайных скачков.
    /// </summary>
    public static (double X, double Y) Offset(int seed, double time)
    {
        double x = 0, y = 0, sum = 0;
        for (int k = 0; k < 3; k++)
        {
            double a = 1.0 / (k + 1);
            double fx = 0.6 + Hash(seed, k * 4 + 1) * 1.9;
            double fy = 0.6 + Hash(seed, k * 4 + 2) * 1.9;
            double px = Hash(seed, k * 4 + 3) * Math.PI * 2;
            double py = Hash(seed, k * 4 + 4) * Math.PI * 2;
            x += a * Math.Sin(fx * time + px);
            y += a * Math.Sin(fy * time + py);
            sum += a;
        }
        return (x / sum, y / sum);
    }

    /// <summary>Через сколько секунд пролетит следующая комета: от 20 до 60.</summary>
    public static double NextCometDelay(Random rng) => 20 + rng.NextDouble() * 40;

    private static double Approach(double value, double target, double rate, double dt) =>
        target + (value - target) * Math.Exp(-rate * dt);

    private static double Clamp01(double v) => double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 1);

    /// <summary>Детерминированное псевдослучайное число [0, 1) по seed и номеру.</summary>
    private static double Hash(int seed, int n)
    {
        double s = Math.Sin(seed * 12.9898 + n * 78.233) * 43758.5453;
        return s - Math.Floor(s);
    }
}

/// <summary>
/// Красные вспышки отдельных точек во время ответа: чем громче голос, тем чаще точка
/// (вместе со своими линиями) вспыхивает красным; вспышка гаснет за ~0,4 с. Вне «говорю» новых нет.
/// </summary>
public sealed class BrainFlashes
{
    private readonly double[] _v;
    private readonly Random _rng;

    public BrainFlashes(int count, Random rng)
    {
        _v = new double[count];
        _rng = rng;
    }

    /// <summary>Яркость вспышки точки 0..1.</summary>
    public double this[int i] => _v[i];

    public void Step(double dt, bool speaking, double audio)
    {
        if (double.IsNaN(dt) || dt <= 0) return;
        dt = Math.Min(dt, BrainMotion.MaxStep);
        audio = double.IsNaN(audio) ? 0 : Math.Clamp(audio, 0, 1);
        double fade = Math.Exp(-dt * 6);
        double chance = speaking ? audio * dt * 3 : 0;
        for (int i = 0; i < _v.Length; i++)
        {
            _v[i] *= fade;
            if (_v[i] < 0.01) _v[i] = 0;
            if (chance > 0 && _rng.NextDouble() < chance) _v[i] = 1;
        }
    }
}
