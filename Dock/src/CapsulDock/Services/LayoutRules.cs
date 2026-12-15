using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CapsulDock.Services;

/// <summary>Раскладка окон: имя, свои фразы для Капсы и программы по местам.</summary>
public sealed class WindowLayout
{
    public string Name { get; set; } = "";
    /// <summary>Свои фразы через запятую («за работу, рабочий стол»).</summary>
    public string Phrases { get; set; } = "";
    public List<LayoutSlot> Slots { get; set; } = new();
}

/// <summary>Программа в раскладке: что запустить, на каком мониторе и в какой части экрана.</summary>
public sealed class LayoutSlot
{
    /// <summary>Путь к .exe или .lnk (пусто — только расставить уже открытое окно).</summary>
    public string Path { get; set; } = "";
    /// <summary>Имя процесса без .exe — по нему ищем открытое окно.</summary>
    public string Process { get; set; } = "";
    /// <summary>Как показывать в настройках.</summary>
    public string Name { get; set; } = "";
    /// <summary>Запустить, если не открыта.</summary>
    public bool Launch { get; set; } = true;
    /// <summary>Имя устройства монитора (\\.\DISPLAY1); если его нет — по номеру, потом основной.</summary>
    public string Monitor { get; set; } = "";
    public int MonitorIndex { get; set; } = 1;
    /// <summary>Часть экрана: см. <see cref="LayoutRules.Areas"/>.</summary>
    public string Area { get; set; } = "full";
    /// <summary>Своя область — доли рабочей области монитора (0..1).</summary>
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; } = 1;
    public double H { get; set; } = 1;
}

/// <summary>Доли рабочей области монитора.</summary>
public readonly record struct Frac(double X, double Y, double W, double H);

/// <summary>Чистая логика раскладок: области, распознавание текущего положения окна и поиск раскладки по фразе.</summary>
public static class LayoutRules
{
    public static readonly (string Id, string Name)[] Areas =
    {
        ("full", "Весь экран"),
        ("left", "Левая половина"),
        ("right", "Правая половина"),
        ("top", "Верхняя половина"),
        ("bottom", "Нижняя половина"),
        ("left-third", "Левая треть"),
        ("center-third", "Средняя треть"),
        ("right-third", "Правая треть"),
        ("left-two-thirds", "Левые две трети"),
        ("right-two-thirds", "Правые две трети"),
        ("custom", "Своя область"),
    };

    /// <summary>Доли рабочей области для части экрана.</summary>
    public static Frac Fraction(string area, Frac custom) => area switch
    {
        "left" => new Frac(0, 0, 0.5, 1),
        "right" => new Frac(0.5, 0, 0.5, 1),
        "top" => new Frac(0, 0, 1, 0.5),
        "bottom" => new Frac(0, 0.5, 1, 0.5),
        "left-third" => new Frac(0, 0, 1 / 3.0, 1),
        "center-third" => new Frac(1 / 3.0, 0, 1 / 3.0, 1),
        "right-third" => new Frac(2 / 3.0, 0, 1 / 3.0, 1),
        "left-two-thirds" => new Frac(0, 0, 2 / 3.0, 1),
        "right-two-thirds" => new Frac(1 / 3.0, 0, 2 / 3.0, 1),
        "custom" => Clamp(custom),
        _ => new Frac(0, 0, 1, 1),
    };

    /// <summary>Прямоугольник окна в пикселях внутри рабочей области.</summary>
    public static (int X, int Y, int W, int H) Place(string area, Frac custom, int left, int top, int width, int height)
    {
        Frac f = Fraction(area, custom);
        int x = left + (int)Math.Round(f.X * width);
        int y = top + (int)Math.Round(f.Y * height);
        int r = left + (int)Math.Round((f.X + f.W) * width);
        int b = top + (int)Math.Round((f.Y + f.H) * height);
        return (x, y, Math.Max(100, r - x), Math.Max(80, b - y));
    }

    /// <summary>
    /// Какая часть экрана ближе к положению окна. Нет похожей (с допуском 3%) — «custom» с долями.
    /// </summary>
    public static (string Area, Frac Custom) Detect(int x, int y, int w, int h, int left, int top, int width, int height)
    {
        if (width <= 0 || height <= 0) return ("full", new Frac(0, 0, 1, 1));
        var f = Clamp(new Frac((x - left) / (double)width, (y - top) / (double)height, w / (double)width, h / (double)height));
        foreach (var (id, _) in Areas)
        {
            if (id == "custom") continue;
            Frac a = Fraction(id, default);
            if (Near(a.X, f.X) && Near(a.Y, f.Y) && Near(a.W, f.W) && Near(a.H, f.H)) return (id, a);
        }
        return ("custom", Round(f));
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) <= 0.03;

    private static Frac Round(Frac f) =>
        new(Math.Round(f.X, 3), Math.Round(f.Y, 3), Math.Round(f.W, 3), Math.Round(f.H, 3));

    public static Frac Clamp(Frac f)
    {
        double x = Math.Clamp(double.IsFinite(f.X) ? f.X : 0, 0, 0.95);
        double y = Math.Clamp(double.IsFinite(f.Y) ? f.Y : 0, 0, 0.95);
        double w = Math.Clamp(double.IsFinite(f.W) ? f.W : 1, 0.05, 1 - x);
        double h = Math.Clamp(double.IsFinite(f.H) ? f.H : 1, 0.05, 1 - y);
        return new Frac(x, y, w, h);
    }

    /// <summary>Свои фразы раскладки (через запятую или точку с запятой).</summary>
    public static IEnumerable<string> PhrasesOf(WindowLayout l) =>
        (l.Phrases ?? "").Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => p.Length > 0);

    public static string Normalize(string s)
    {
        string t = (s ?? "").ToLowerInvariant().Replace('ё', 'е');
        t = Regex.Replace(t, @"[^\w\s]", " ");
        return Regex.Replace(t, @"\s+", " ").Trim();
    }

    private static readonly HashSet<string> Filler = new() { "для", "на", "в", "во", "режим", "режима", "раскладка", "раскладку", "раскладки", "пожалуйста", "окна", "мне" };

    /// <summary>
    /// Раскладка по сказанному: точное имя или своя фраза, иначе — все значимые слова имени совпали по основе
    /// («разложи окна для работы» → «Работа», «рабочий режим» → «Рабочий»). null — ничего не подошло.
    /// </summary>
    public static WindowLayout? Find(IEnumerable<WindowLayout> layouts, string spoken)
    {
        string t = Normalize(spoken);
        if (t.Length == 0) return null;
        List<WindowLayout> list = layouts.Where(l => l.Name.Trim().Length > 0 || PhrasesOf(l).Any()).ToList();
        foreach (WindowLayout l in list)
            if (Normalize(l.Name) == t || PhrasesOf(l).Any(p => Normalize(p) == t))
                return l;

        string[] said = Words(t);
        if (said.Length == 0) return null;
        WindowLayout? best = null;
        int bestWords = 0;
        foreach (WindowLayout l in list)
        {
            foreach (string candidate in PhrasesOf(l).Prepend(l.Name))
            {
                string[] want = Words(Normalize(candidate));
                if (want.Length == 0) continue;
                // все слова имени есть в сказанном, а в сказанном нет лишнего больше одного слова
                if (!want.All(w => said.Any(s => SameStem(w, s)))) continue;
                if (said.Length - want.Length > 1) continue;
                if (want.Length > bestWords)
                {
                    best = l;
                    bestWords = want.Length;
                }
            }
        }
        return best;
    }

    private static string[] Words(string t) => t.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !Filler.Contains(w)).ToArray();

    /// <summary>Одно слово в разных падежах: общая основа хотя бы в 4 буквы (или слово целиком, если короче).</summary>
    public static bool SameStem(string a, string b)
    {
        if (a == b) return true;
        int min = Math.Min(a.Length, b.Length);
        if (min < 3) return false;
        int need = min <= 4 ? min - 1 : Math.Max(4, min - 2);
        int common = 0;
        while (common < min && a[common] == b[common]) common++;
        return common >= need;
    }

    /// <summary>Имя новой раскладки: «Раскладка 1», «Раскладка 2»…</summary>
    public static string NewName(IEnumerable<WindowLayout> layouts)
    {
        var names = new HashSet<string>(layouts.Select(l => l.Name.Trim()), StringComparer.OrdinalIgnoreCase);
        for (int i = 1; ; i++)
            if (!names.Contains($"Раскладка {i}")) return $"Раскладка {i}";
    }
}
