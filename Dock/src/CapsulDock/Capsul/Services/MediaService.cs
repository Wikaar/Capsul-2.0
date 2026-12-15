using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.ApplicationModel;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace WikarIsland.Services;

/// <summary>Что играет сейчас — снимок для интерфейса.</summary>
public sealed class MediaInfo
{
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public bool IsPlaying { get; init; }
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    public DateTimeOffset PositionUpdated { get; init; }
    public ImageSource? Cover { get; init; }
    public ImageSource? AppIcon { get; init; }
    public string AppName { get; init; } = "";
    public string AppId { get; init; } = "";

    /// <summary>Основной цвет обложки (для свечения пилюли и эквалайзера).</summary>
    public Color? Accent { get; init; }

    /// <summary>Позиция «сейчас» с учётом времени, прошедшего с последнего обновления.</summary>
    public TimeSpan LivePosition
    {
        get
        {
            TimeSpan pos = Position;
            if (IsPlaying && PositionUpdated != default)
                pos += DateTimeOffset.Now - PositionUpdated;
            if (Duration > TimeSpan.Zero && pos > Duration) pos = Duration;
            return pos < TimeSpan.Zero ? TimeSpan.Zero : pos;
        }
    }
}

/// <summary>
/// Системные медиа-контролы Windows (то, что видно во всплывающем окне громкости): Яндекс Музыка, Spotify,
/// браузеры с YouTube и т. д. Один сервис на весь Capsul Dock: его читают и ядро Капсулы, и виджеты дока.
///
/// У одной программы может быть несколько сессий сразу — у Капсулы своя на радио, на Яндекс Музыку и т. д.,
/// и все с одинаковым именем приложения. Поэтому сессия выбирается заново при каждом обновлении:
/// из играющих — та, что начала играть последней.
/// </summary>
public sealed class MediaService
{
    private static readonly HttpClient Http = CreateHttp();
    private readonly Dispatcher _ui = Application.Current.Dispatcher;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly DispatcherTimer _poll;
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    /// <summary>Подписанные сессии по их адресу в Windows (обёртки .NET могут создаваться заново при каждом опросе).</summary>
    private readonly Dictionary<IntPtr, GlobalSystemMediaTransportControlsSession> _subscribed = new();
    /// <summary>Когда сессия начала играть — чтобы из нескольких играющих брать последнюю.</summary>
    private readonly Dictionary<IntPtr, DateTime> _startedAt = new();
    /// <summary>Обложки, найденные по названию песни (плеер свою не дал).</summary>
    private readonly Dictionary<string, ImageSource> _foundCovers = new();
    private readonly HashSet<string> _lookups = new();
    private bool _again;
    private string _coverKey = "";
    private ImageSource? _cover;
    private Color? _accent;
    private string _iconKey = "";
    private (ImageSource? icon, string name) _icon;

    public MediaInfo? Current { get; private set; }

    /// <summary>Любое обновление (в том числе позиция трека) — для пилюли, панели и помощника.</summary>
    public event Action? Changed;

    /// <summary>Сменились песня, обложка или пауза — виджетам дока, чтобы не перерисовываться при каждом опросе.</summary>
    public event Action? TrackChanged;

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        h.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "CapsulDock (+https://github.com/Wikaar/Capsul-Dock)");
        return h;
    }

    public MediaService()
    {
        // события приходят не от всех плееров — подстраховываемся опросом
        _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _poll.Tick += (_, _) => _ = RefreshAsync();
    }

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) => _ui.BeginInvoke(() => _ = RefreshAsync());
            _manager.SessionsChanged += (_, _) => _ui.BeginInvoke(() => _ = RefreshAsync());
            _poll.Start();
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            App.LogError(ex);
        }
    }

    /// <summary>Постоянный «адрес» сессии: один и тот же для одной сессии, какой бы обёрткой её ни вернул Windows.</summary>
    private static IntPtr Id(GlobalSystemMediaTransportControlsSession s)
    {
        try { return ((WinRT.IWinRTObject)s).NativeObject.ThisPtr; }
        catch { return IntPtr.Zero; }
    }

    private void Subscribe(IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions)
    {
        var alive = new HashSet<IntPtr>();
        foreach (var s in sessions)
        {
            IntPtr id = Id(s);
            alive.Add(id);
            if (_subscribed.ContainsKey(id)) continue;
            _subscribed[id] = s;
            s.MediaPropertiesChanged += OnSessionChanged;
            s.PlaybackInfoChanged += OnSessionChanged;
            s.TimelinePropertiesChanged += OnTimelineChanged;
            if (IsPlaying(s)) _startedAt[id] = DateTime.UtcNow;
        }
        // закрытые сессии — отписываемся
        foreach (IntPtr gone in _subscribed.Keys.Where(k => !alive.Contains(k)).ToList())
        {
            var old = _subscribed[gone];
            try
            {
                old.MediaPropertiesChanged -= OnSessionChanged;
                old.PlaybackInfoChanged -= OnSessionChanged;
                old.TimelinePropertiesChanged -= OnTimelineChanged;
            }
            catch
            {
                // сессия уже уничтожена
            }
            _subscribed.Remove(gone);
            _startedAt.Remove(gone);
        }
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        // заиграла — запоминаем момент: эта сессия теперь «главная»; встала на паузу — забываем
        bool playing = IsPlaying(sender);
        IntPtr id = Id(sender);
        _ui.BeginInvoke(() =>
        {
            if (playing)
            {
                if (!_startedAt.TryGetValue(id, out DateTime at) || at == DateTime.MinValue) _startedAt[id] = DateTime.UtcNow;
            }
            else
            {
                _startedAt[id] = DateTime.MinValue;
            }
            _ = RefreshAsync();
        });
    }

    private void OnTimelineChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        // позиция нужна только у показанной сессии
        if (_session != null && Id(sender) == Id(_session)) _ui.BeginInvoke(() => _ = RefreshAsync());
    }

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession? s)
    {
        try { return s?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
        catch { return false; }
    }

    private GlobalSystemMediaTransportControlsSession? PickSession()
    {
        if (_manager == null) return null;
        try
        {
            IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions = _manager.GetSessions();
            Subscribe(sessions);
            var playing = sessions.Where(s => IsPlaying(s)).ToList();
            if (playing.Count > 0)
            {
                // сессия, которая заиграла последней (Яндекс Музыка после радио и т. п.)
                foreach (var p in playing)
                {
                    // играет, но момент начала не застали (опрос) — считаем, что начала сейчас
                    IntPtr id = Id(p);
                    if (!_startedAt.TryGetValue(id, out DateTime at) || at == DateTime.MinValue) _startedAt[id] = DateTime.UtcNow;
                }
                return playing.OrderByDescending(p => _startedAt[Id(p)]).First();
            }
            // ничего не играет — оставляем ту, что была (на паузе), иначе текущую по мнению Windows
            if (_session != null)
            {
                IntPtr cur = Id(_session);
                GlobalSystemMediaTransportControlsSession? same = sessions.FirstOrDefault(x => Id(x) == cur);
                if (same != null) return same;
            }
            return _manager.GetCurrentSession() ?? sessions.FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private async Task RefreshAsync()
    {
        // обновление уже идёт — повторим сразу после него, а не копим очередь
        if (!await _gate.WaitAsync(0))
        {
            _again = true;
            return;
        }
        try
        {
            do
            {
                _again = false;
                await RefreshOnceAsync();
            }
            while (_again);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RefreshOnceAsync()
    {
        try
        {
            GlobalSystemMediaTransportControlsSession? s = PickSession();
            _session = s;

            // встроенный плеер острова (Яндекс Музыка, YouTube Music, Spotify) важнее, пока играет
            // или пока никто другой не играет — тогда пилюля и Капсулка видят его как любой другой плеер
            if (App.Music?.Snapshot() is { } own && (own.IsPlaying || !IsPlaying(s)))
            {
                Publish(own);
                return;
            }

            if (s == null)
            {
                Publish(null);
                return;
            }

            var props = await s.TryGetMediaPropertiesAsync();
            var playback = s.GetPlaybackInfo();
            var timeline = s.GetTimelineProperties();
            string appId = s.SourceAppUserModelId ?? "";

            if (props == null || string.IsNullOrWhiteSpace(props.Title))
            {
                Publish(null);
                return;
            }

            string title = props.Title;
            string artist = props.Artist ?? "";
            string coverKey = appId + "|" + title + "|" + artist;
            if (coverKey != _coverKey)
            {
                _coverKey = coverKey;
                _cover = await ReadImageAsync(props.Thumbnail);
                // плеер не дал обложку (или её не прочитать из другой программы) — ищем по названию песни
                if (_cover == null)
                {
                    if (_foundCovers.TryGetValue(coverKey, out ImageSource? found)) _cover = found;
                    else _ = LookupCoverAsync(coverKey, artist, title);
                }
                _accent = _cover is BitmapSource bmp ? ColorHelper.Dominant(bmp) : null;
            }

            if (appId != _iconKey)
            {
                _iconKey = appId;
                _icon = await AppIconHelper.GetAsync(appId);
            }

            Publish(new MediaInfo
            {
                Title = title,
                Artist = artist,
                IsPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                Position = timeline?.Position ?? TimeSpan.Zero,
                Duration = timeline != null ? timeline.EndTime - timeline.StartTime : TimeSpan.Zero,
                PositionUpdated = timeline?.LastUpdatedTime ?? default,
                Cover = _cover,
                Accent = _accent,
                AppIcon = _icon.icon,
                AppName = _icon.name,
                AppId = appId,
            });
        }
        catch (Exception ex)
        {
            App.LogError(ex);
        }
    }

    private void Publish(MediaInfo? info)
    {
        MediaInfo? before = Current;
        Current = info;
        Changed?.Invoke();
        // для виджетов дока — только когда сменилось то, что они показывают
        bool track = before == null || info == null
            ? before != info
            : before.Title != info.Title || before.Artist != info.Artist
              || before.IsPlaying != info.IsPlaying || before.Cover != info.Cover;
        if (track) TrackChanged?.Invoke();
    }

    /// <summary>Обложка песни из каталога iTunes (как у радио в Капсуле): только если совпал исполнитель.</summary>
    private async Task LookupCoverAsync(string key, string artist, string title)
    {
        if (!_lookups.Add(key)) return;
        if (_lookups.Count > 200) _lookups.Clear();
        // у радио исполнитель часто записан в названии: «Исполнитель - Песня»
        if (string.IsNullOrWhiteSpace(artist))
        {
            foreach (string sep in new[] { " - ", " – ", " — " })
            {
                int i = title.IndexOf(sep, StringComparison.Ordinal);
                if (i > 0)
                {
                    artist = title[..i].Trim();
                    title = title[(i + sep.Length)..].Trim();
                    break;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(artist) || string.IsNullOrWhiteSpace(title)) return;
        try
        {
            string term = Uri.EscapeDataString($"{artist} {title}");
            string json = await Http.GetStringAsync($"https://itunes.apple.com/search?term={term}&media=music&entity=song&limit=5");
            string? url = null;
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                if (doc.RootElement.TryGetProperty("results", out JsonElement results))
                {
                    foreach (JsonElement r in results.EnumerateArray())
                    {
                        string? found = r.TryGetProperty("artistName", out JsonElement a) ? a.GetString() : null;
                        string? art = r.TryGetProperty("artworkUrl100", out JsonElement u) ? u.GetString() : null;
                        if (art == null || !SameArtist(found, artist)) continue;
                        url = art.Replace("100x100bb", "600x600bb", StringComparison.Ordinal);
                        break;
                    }
                }
            }
            if (url == null) return;
            byte[] bytes = await Http.GetByteArrayAsync(url);
            if (bytes.Length < 16) return;
            if (ImageFromBytes(bytes, 300) is not { } cover) return;
            _ui.Invoke(() =>
            {
                _foundCovers[key] = cover;
                if (_foundCovers.Count > 60) _foundCovers.Remove(_foundCovers.Keys.First());
                if (_coverKey == key)
                {
                    _cover = cover;
                    _accent = cover is BitmapSource bmp ? ColorHelper.Dominant(bmp) : null;
                    _ = RefreshAsync();
                }
            });
        }
        catch
        {
            // нет сети или не нашли — без обложки
        }
    }

    private static string Norm(string? s) => new((s ?? "").ToLowerInvariant().Replace('ё', 'е').Where(char.IsLetterOrDigit).ToArray());

    private static bool SameArtist(string? found, string wanted)
    {
        string x = Norm(found), y = Norm(wanted);
        if (x.Length < 2 || y.Length < 2) return false;
        return x == y || x.Contains(y, StringComparison.Ordinal) || y.Contains(x, StringComparison.Ordinal);
    }

    private static async Task<ImageSource?> ReadImageAsync(IRandomAccessStreamReference? reference)
    {
        if (reference == null) return null;
        try
        {
            using IRandomAccessStreamWithContentType stream = await reference.OpenReadAsync();
            using Stream net = stream.AsStreamForRead();
            var ms = new MemoryStream();
            await net.CopyToAsync(ms);
            return ms.Length < 16 ? null : ImageFromBytes(ms.ToArray(), 300);
        }
        catch
        {
            return null;
        }
    }

    public static ImageSource? ImageFromBytes(byte[] bytes, int decodeWidth)
    {
        if (bytes.Length == 0) return null;
        try
        {
            return Decode(bytes, decodeWidth);
        }
        catch
        {
            return null; // битая картинка
        }
    }

    private static ImageSource Decode(byte[] bytes, int decodeWidth)
    {
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = new MemoryStream(bytes);
        img.DecodePixelWidth = decodeWidth;
        img.EndInit();
        img.Freeze();
        return img;
    }

    /// <summary>Перечитать «что играет» (встроенный плеер сообщает о своих изменениях сам).</summary>
    public void Refresh() => _ui.BeginInvoke(() => _ = RefreshAsync());

    // ---------- управление ----------

    /// <summary>Сейчас показан встроенный плеер острова — команды идут ему, а не системному медиапульту.</summary>
    private static bool Own => App.Music != null && App.Media.Current?.AppId.StartsWith(MusicHub.AppIdPrefix, StringComparison.Ordinal) == true;

    public async void PlayPause()
    {
        if (Own) { App.Music.PlayPause(); return; }
        try { if (_session != null) await _session.TryTogglePlayPauseAsync(); } catch { }
    }

    public async void Next()
    {
        if (Own) { App.Music.Next(); return; }
        try { if (_session != null) await _session.TrySkipNextAsync(); } catch { }
    }

    public async void Previous()
    {
        if (Own) { App.Music.Previous(); return; }
        try { if (_session != null) await _session.TrySkipPreviousAsync(); } catch { }
    }

    public async void Seek(TimeSpan position)
    {
        if (Own) { App.Music.Seek(position); return; }
        try { if (_session != null) await _session.TryChangePlaybackPositionAsync(position.Ticks); } catch { }
    }
}

/// <summary>Яркий основной цвет картинки.</summary>
internal static class ColorHelper
{
    public static Color? Dominant(BitmapSource source)
    {
        try
        {
            double scale = 24.0 / Math.Max(source.PixelWidth, source.PixelHeight);
            BitmapSource small = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            var bgra = new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
            byte[] px = new byte[stride * h];
            bgra.CopyPixels(px, stride, 0);

            double r = 0, g = 0, b = 0, total = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                double pb = px[i], pg = px[i + 1], pr = px[i + 2];
                double max = Math.Max(pr, Math.Max(pg, pb)), min = Math.Min(pr, Math.Min(pg, pb));
                double weight = 0.05 + (max - min) / 255.0 * (max / 255.0); // яркие и насыщенные важнее
                r += pr * weight; g += pg * weight; b += pb * weight; total += weight;
            }
            if (total <= 0) return null;
            r /= total; g /= total; b /= total;

            // поднимаем яркость, чтобы свечение было видно на тёмном
            double m = Math.Max(r, Math.Max(g, b));
            if (m < 1) return Color.FromRgb(200, 200, 210);
            double k = Math.Min(255 / m, 1.6);
            return Color.FromRgb((byte)Math.Min(255, r * k), (byte)Math.Min(255, g * k), (byte)Math.Min(255, b * k));
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>Иконка и имя программы-источника звука по её AppUserModelId.</summary>
internal static class AppIconHelper
{
    public static async Task<(ImageSource? icon, string name)> GetAsync(string appId)
    {
        if (string.IsNullOrEmpty(appId)) return (null, "");

        // 1) приложения из Microsoft Store и программы, зарегистрированные в меню «Пуск» (Windows 10 2004+)
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        try
        {
            AppInfo info = AppInfo.GetFromAppUserModelId(appId);
            string name = info.DisplayInfo.DisplayName;
            var logo = info.DisplayInfo.GetLogo(new Windows.Foundation.Size(64, 64));
            ImageSource? icon = null;
            if (logo != null)
            {
                using IRandomAccessStreamWithContentType stream = await logo.OpenReadAsync();
                using Stream net = stream.AsStreamForRead();
                var ms = new MemoryStream();
                await net.CopyToAsync(ms);
                icon = MediaService.ImageFromBytes(ms.ToArray(), 64);
            }
            if (icon != null) return (icon, name);
        }
        catch
        {
            // не нашли — пробуем через процесс
        }

        // 2) обычные программы: ищем процесс по имени exe и берём иконку из файла
        try
        {
            string exe = Path.GetFileNameWithoutExtension(appId.Split('!')[0]);
            string tail = appId.Split('.', '!').Last();
            Process? process = Process.GetProcessesByName(exe).FirstOrDefault()
                               ?? Process.GetProcesses().FirstOrDefault(p =>
                                   p.MainWindowHandle != IntPtr.Zero &&
                                   p.ProcessName.Contains(tail, StringComparison.OrdinalIgnoreCase));
            string? path = process?.MainModule?.FileName;
            if (path != null)
            {
                using System.Drawing.Icon? icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
                if (icon != null)
                {
                    BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    src.Freeze();
                    string name = process!.MainModule?.FileVersionInfo.FileDescription ?? process.ProcessName;
                    return (src, string.IsNullOrWhiteSpace(name) ? process.ProcessName : name);
                }
            }
        }
        catch
        {
            // нет доступа к процессу — останется значок по умолчанию
        }

        return (null, appId);
    }
}
