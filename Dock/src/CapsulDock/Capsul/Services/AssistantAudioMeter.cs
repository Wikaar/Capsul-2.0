using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Dsp;
using NAudio.Wave;

namespace WikarIsland.Services;

/// <summary>
/// Громкость и полосы частот голоса Капсулки — только её собственного звука, не микрофона и не всей системы.
/// Работает, только пока открыто окно Neural Core (Attach/Detach); иначе все вызовы — пустые проверки.
///
/// Откуда берётся звук:
/// • фразы Edge / Fish Audio / кэша (mp3) и запасной голос Windows (wav): копия готовых байтов раскладывается
///   на огибающую в фоне (Media Foundation, кадры по 10 мс), воспроизведение не трогается и не ждёт;
///   кадр выбирается по времени от начала проигрывания;
/// • Gemini Live: PCM ответа модели перехватывается в цепочке NAudio до громкости (<see cref="Tap"/>) —
///   в аудиопотоке только копия в кольцевой буфер, БПФ считается в отдельном таймере.
/// Итог сглаживается (быстрая атака, плавный спад) и читается окном на кадре отрисовки.
/// </summary>
public static class AssistantAudioMeter
{
    private const int FramesPerSecond = 100; // кадр огибающей — 10 мс
    private const int TickMs = 16;

    private static readonly object Gate = new();
    private static int _users;
    private static Timer? _timer;

    private static float _level, _bass, _mid, _high;

    public static float Level => Volatile.Read(ref _level);
    public static float Bass => Volatile.Read(ref _bass);
    public static float Mid => Volatile.Read(ref _mid);
    public static float High => Volatile.Read(ref _high);

    /// <summary>Анализ нужен: окно ядра открыто и реакция на голос не выключена в настройках.</summary>
    public static bool Active => Volatile.Read(ref _users) > 0 && App.Settings.NeuralCoreAudio;

    /// <summary>Сбой голоса или Gemini Live (на потоке интерфейса) — ядро ненадолго показывает ошибку.</summary>
    public static event Action? Error;

    public static void ReportError()
    {
        if (Error == null) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Error?.Invoke());
    }

    public static void Attach()
    {
        lock (Gate)
        {
            if (++_users == 1) _timer = new Timer(_ => Tick(), null, 0, TickMs);
        }
    }

    public static void Detach()
    {
        lock (Gate)
        {
            if (_users == 0 || --_users > 0) return;
            _timer?.Dispose();
            _timer = null;
            _clip = null;
            Volatile.Write(ref _level, 0);
            Volatile.Write(ref _bass, 0);
            Volatile.Write(ref _mid, 0);
            Volatile.Write(ref _high, 0);
        }
    }

    // ---------- фразы: mp3 / wav ----------

    private sealed class Clip
    {
        public float[] Level = Array.Empty<float>();
        public float[] Bass = Array.Empty<float>();
        public float[] Mid = Array.Empty<float>();
        public float[] High = Array.Empty<float>();
        public volatile int Frames;       // > 0 — огибающая готова
        public long StartTimestamp;       // Stopwatch: когда пошёл звук (0 — ещё не пошёл)
    }

    private static volatile Clip? _clip;

    /// <summary>
    /// Фраза вот-вот заиграет. Байты (mp3 или wav) раскладываются в фоне; возвращает метку фразы
    /// для <see cref="ClipStarted"/> / <see cref="ClipEnded"/> или null, если ядро закрыто.
    /// </summary>
    public static object? BeginClip(byte[] audio) => Active ? BeginClip(() => Task.FromResult(audio)) : null;

    /// <summary>То же, но байты ещё надо достать (поток синтезатора Windows) — достаём тоже в фоне.</summary>
    public static object? BeginClip(Func<Task<byte[]>> load)
    {
        if (!Active) return null;
        var clip = new Clip();
        _clip = clip;
        _ = Task.Run(async () =>
        {
            try
            {
                Analyze(clip, await load());
            }
            catch (Exception ex)
            {
                // не разобрали — ядро просто покажет «говорю» без пульса в такт
                App.LogError(new InvalidOperationException("Neural Core: не удалось разобрать звук фразы", ex));
            }
        });
        return clip;
    }

    /// <summary>Звук фразы пошёл (можно звать повторно — уточняет момент старта).</summary>
    public static void ClipStarted(object? token)
    {
        if (token is Clip clip && ReferenceEquals(_clip, clip)) Interlocked.Exchange(ref clip.StartTimestamp, Stopwatch.GetTimestamp());
    }

    /// <summary>Фраза доиграла или её перебили — огибающая больше не нужна, значения плавно гаснут.</summary>
    public static void ClipEnded(object? token)
    {
        if (token is Clip clip && ReferenceEquals(_clip, clip)) _clip = null;
    }

    private static void Analyze(Clip clip, byte[] audio)
    {
        if (audio.Length < 64) return;
        using var reader = new StreamMediaFoundationReader(new MemoryStream(audio, writable: false));
        ISampleProvider sp = reader.ToSampleProvider();
        int channels = sp.WaveFormat.Channels;
        int rate = sp.WaveFormat.SampleRate;

        // вся фраза в моно (фразы короткие: не больше пары минут)
        int max = rate * 120;
        var mono = new float[Math.Min(max, Math.Max(rate, (int)(reader.Length / Math.Max(1, reader.WaveFormat.BlockAlign)) + rate))];
        var buf = new float[4096 * channels];
        int count = 0, read;
        while (count < mono.Length && (read = sp.Read(buf, 0, buf.Length)) > 0)
        {
            for (int i = 0; i + channels <= read && count < mono.Length; i += channels)
            {
                float s = 0;
                for (int c = 0; c < channels; c++) s += buf[i + c];
                mono[count++] = s / channels;
            }
        }
        if (count == 0) return;

        int hop = rate / FramesPerSecond;
        int frames = count / hop + 1;
        var level = new float[frames];
        var bass = new float[frames];
        var mid = new float[frames];
        var high = new float[frames];
        var analyzer = new BandAnalyzer(rate);
        for (int f = 0; f < frames; f++)
        {
            int start = f * hop;
            level[f] = Db(Rms(mono, start, Math.Min(hop, count - start)));
            analyzer.Measure(mono, start + hop / 2, count, out bass[f], out mid[f], out high[f]);
        }

        // нормируем по самой фразе: громкая слоговая часть — 1, тишина — 0; так пульс виден и у тихих голосов
        NormalizeDb(level, 36);
        NormalizeDb(bass, 42);
        NormalizeDb(mid, 42);
        NormalizeDb(high, 42);
        clip.Level = level;
        clip.Bass = bass;
        clip.Mid = mid;
        clip.High = high;
        clip.Frames = frames;
    }

    private static void NormalizeDb(float[] db, float range)
    {
        float top = -200;
        foreach (float v in db) top = Math.Max(top, v);
        float floor = top - range;
        for (int i = 0; i < db.Length; i++) db[i] = Math.Clamp((db[i] - floor) / range, 0f, 1f);
    }

    // ---------- Gemini Live: PCM ответа ----------

    private const int RingSize = 1 << 15;
    private static readonly float[] Ring = new float[RingSize];
    private static long _ringWrite;      // всего записано сэмплов
    private static int _ringRate = 24000;
    private static long _liveSoundAt;    // Stopwatch: последний не нулевой звук

    /// <summary>
    /// Звено цепочки NAudio: отдаёт звук дальше как есть и, только когда ядро открыто, копирует его в кольцевой буфер.
    /// Ставится до громкости и пересэмплирования — сюда попадает только голос модели.
    /// </summary>
    public sealed class Tap : ISampleProvider
    {
        private readonly ISampleProvider _source;

        public Tap(ISampleProvider source) => _source = source;

        public WaveFormat WaveFormat => _source.WaveFormat;

        public int Read(float[] buffer, int offset, int count)
        {
            int n = _source.Read(buffer, offset, count);
            if (n > 0 && Active) Feed(buffer, offset, n, WaveFormat.SampleRate, WaveFormat.Channels);
            return n;
        }
    }

    private static void Feed(float[] buffer, int offset, int count, int rate, int channels)
    {
        _ringRate = rate;
        long write = Volatile.Read(ref _ringWrite);
        bool sound = false;
        for (int i = offset; i + channels <= offset + count; i += channels)
        {
            float s = buffer[i];
            if (s > 1e-4f || s < -1e-4f) sound = true;
            Ring[(int)(write++ & (RingSize - 1))] = s;
        }
        Volatile.Write(ref _ringWrite, write);
        if (sound) Volatile.Write(ref _liveSoundAt, Stopwatch.GetTimestamp());
    }

    // ---------- таймер анализа (не поток звука и не поток интерфейса) ----------

    private static readonly float[] LiveWindow = new float[1024];
    private static BandAnalyzer? _liveAnalyzer;
    private static float _liveTopDb = -30;

    private static int _ticking;

    private static void Tick()
    {
        if (Interlocked.Exchange(ref _ticking, 1) == 1) return; // прошлый тик ещё считает — этот пропускаем
        try
        {
            float l = 0, b = 0, m = 0, h = 0;
            long now = Stopwatch.GetTimestamp();
            Clip? clip = _clip;
            long start = clip == null ? 0 : Interlocked.Read(ref clip.StartTimestamp);
            if (clip is { Frames: > 0 } && start > 0)
            {
                int f = (int)((now - start) * FramesPerSecond / Stopwatch.Frequency);
                if (f >= 0 && f < clip.Frames)
                {
                    l = clip.Level[f];
                    b = clip.Bass[f];
                    m = clip.Mid[f];
                    h = clip.High[f];
                }
            }
            else if ((now - Volatile.Read(ref _liveSoundAt)) < Stopwatch.Frequency / 4)
            {
                MeasureLive(out l, out b, out m, out h);
            }

            Smooth(ref _level, l);
            Smooth(ref _bass, b);
            Smooth(ref _mid, m);
            Smooth(ref _high, h);
        }
        catch
        {
            // визуализация не должна ронять программу
        }
        finally
        {
            Volatile.Write(ref _ticking, 0);
        }
    }

    /// <summary>Быстро вверх (слог), плавно вниз (паузы между словами и кусками не обрывают движение).</summary>
    private static void Smooth(ref float field, float target)
    {
        float v = Volatile.Read(ref field);
        v += (target - v) * (target > v ? 0.55f : 0.12f);
        if (v < 0.002f) v = 0;
        Volatile.Write(ref field, v);
    }

    private static void MeasureLive(out float level, out float bass, out float mid, out float high)
    {
        int rate = _ringRate;
        if (_liveAnalyzer == null || _liveAnalyzer.Rate != rate) _liveAnalyzer = new BandAnalyzer(rate);
        int n = Math.Min(LiveWindow.Length, _liveAnalyzer.Size);
        // WasapiOut читает звук примерно на 60–100 мс раньше, чем он слышен: берём окно с той же задержкой
        long end = Volatile.Read(ref _ringWrite) - rate * 6 / 100;
        long from = end - n;
        if (from < 0)
        {
            level = bass = mid = high = 0;
            return;
        }
        for (int i = 0; i < n; i++) LiveWindow[i] = Ring[(int)((from + i) & (RingSize - 1))];

        int hop = rate / FramesPerSecond;
        float db = Db(Rms(LiveWindow, n - hop, hop));
        // поток бесконечный — вместо нормировки по фразе плавающий «потолок»
        _liveTopDb = Math.Max(db, Math.Max(-30, _liveTopDb - 0.05f));
        level = Math.Clamp((db - (_liveTopDb - 36)) / 36, 0f, 1f);
        _liveAnalyzer.Measure(LiveWindow, n / 2, n, out float bdb, out float mdb, out float hdb);
        bass = Math.Clamp((bdb - (_liveTopDb - 50)) / 42, 0f, 1f);
        mid = Math.Clamp((mdb - (_liveTopDb - 50)) / 42, 0f, 1f);
        high = Math.Clamp((hdb - (_liveTopDb - 56)) / 42, 0f, 1f);
    }

    // ---------- общее ----------

    private static float Rms(float[] data, int start, int length)
    {
        if (length <= 0 || start < 0) return 0;
        double sum = 0;
        int end = Math.Min(data.Length, start + length);
        for (int i = start; i < end; i++) sum += data[i] * data[i];
        return (float)Math.Sqrt(sum / Math.Max(1, end - start));
    }

    private static float Db(float amplitude) => 20f * MathF.Log10(amplitude + 1e-6f);

    /// <summary>БПФ с окном Ханна: энергия (дБ) в полосах 80–300 Гц, 300–2000 Гц и 2–8 кГц. Буферы выделяются один раз.</summary>
    private sealed class BandAnalyzer
    {
        public readonly int Rate;
        public readonly int Size;
        private readonly int _m;
        private readonly Complex[] _fft;
        private readonly float[] _window;
        private readonly int _b0, _b1, _m1, _h1;

        public BandAnalyzer(int rate)
        {
            Rate = rate;
            _m = rate > 32000 ? 10 : 9; // окно ~21 мс
            Size = 1 << _m;
            _fft = new Complex[Size];
            _window = new float[Size];
            for (int i = 0; i < Size; i++) _window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Size - 1)));
            int Bin(double hz) => Math.Clamp((int)Math.Round(hz * Size / rate), 1, Size / 2 - 1);
            _b0 = Bin(80);
            _b1 = Bin(300);
            _m1 = Bin(2000);
            _h1 = Bin(Math.Min(8000, rate / 2.0 - 1));
        }

        public void Measure(float[] data, int center, int length, out float bass, out float mid, out float high)
        {
            int from = center - Size / 2;
            for (int i = 0; i < Size; i++)
            {
                int k = from + i;
                _fft[i].X = k >= 0 && k < length ? data[k] * _window[i] : 0;
                _fft[i].Y = 0;
            }
            FastFourierTransform.FFT(true, _m, _fft);
            bass = Band(_b0, _b1);
            mid = Band(_b1, _m1);
            high = Band(_m1, _h1);
        }

        private float Band(int from, int to)
        {
            double sum = 0;
            for (int i = from; i < to; i++) sum += _fft[i].X * _fft[i].X + _fft[i].Y * _fft[i].Y;
            return Db((float)Math.Sqrt(sum / Math.Max(1, to - from)));
        }
    }
}
