using System;
using System.IO;

namespace CapsulDock.Services;

/// <summary>
/// Силуэт вращающегося мозга по кадрам ролика ядра (brain-rim.bin, посчитан заранее из brain.mp4):
/// центр мозга и расстояние до края по углам. По нему концы линий ядра едут вместе с поворотом мозга.
/// Координаты — в долях высоты кадра (y −1…1), x умножен на соотношение сторон ролика.
/// Формат: int кадров, int углов, float кадров/с, затем на кадр — float cx, cy и радиусы по углам.
/// </summary>
public sealed class BrainRim
{
    private readonly float[] _data;
    private readonly int _bins;

    private BrainRim(int frames, int bins, double fps, float[] data)
    {
        Frames = frames;
        _bins = bins;
        Fps = fps;
        _data = data;
    }

    public int Frames { get; }
    public double Fps { get; }
    public double Duration => Frames / Fps;

    /// <summary>Разбор файла; при любой порче — null (ядро тогда рисует линии к кругу).</summary>
    public static BrainRim? Parse(byte[] bytes)
    {
        try
        {
            if (bytes.Length < 12) return null;
            using var r = new BinaryReader(new MemoryStream(bytes));
            int frames = r.ReadInt32(), bins = r.ReadInt32();
            double fps = r.ReadSingle();
            if (frames <= 0 || bins <= 0 || frames > 100_000 || bins > 4096 || !(fps > 0)) return null;
            int count = frames * (bins + 2);
            if (bytes.Length < 12 + count * 4L) return null;
            var data = new float[count];
            for (int i = 0; i < count; i++) data[i] = r.ReadSingle();
            return new BrainRim(frames, bins, fps, data);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Центр мозга в момент ролика <paramref name="seconds"/> (по кругу, с плавным переходом между кадрами).</summary>
    public (double X, double Y) Center(double seconds)
    {
        (int a, int b, double t) = Frame(seconds);
        int sa = a * (_bins + 2), sb = b * (_bins + 2);
        return (_data[sa] + (_data[sb] - _data[sa]) * t, _data[sa + 1] + (_data[sb + 1] - _data[sa + 1]) * t);
    }

    /// <summary>Расстояние от центра до края мозга по направлению <paramref name="angle"/> (радианы, y вниз).</summary>
    public double Radius(double seconds, double angle)
    {
        (int a, int b, double t) = Frame(seconds);
        double ra = RadiusIn(a, angle), rb = RadiusIn(b, angle);
        return ra + (rb - ra) * t;
    }

    private double RadiusIn(int frame, double angle)
    {
        if (double.IsNaN(angle)) angle = 0;
        double f = angle / (2 * Math.PI);
        f -= Math.Floor(f);
        double pos = f * _bins;
        int i = (int)Math.Floor(pos) % _bins, j = (i + 1) % _bins;
        double t = pos - Math.Floor(pos);
        int s = frame * (_bins + 2) + 2;
        return _data[s + i] * (1 - t) + _data[s + j] * t;
    }

    private (int A, int B, double T) Frame(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds)) seconds = 0;
        double pos = seconds * Fps;
        pos -= Math.Floor(pos / Frames) * Frames;
        int a = (int)Math.Floor(pos) % Frames;
        return (a, (a + 1) % Frames, pos - Math.Floor(pos));
    }
}
