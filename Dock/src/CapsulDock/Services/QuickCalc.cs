using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace CapsulDock.Services;

/// <summary>
/// Калькулятор и конвертер единиц для быстрого поиска: «2+2*3», «15% от 200», «sqrt(2)», «5 км в милях»,
/// «10 kg in lb», «100 °F в °C», «3 Meilen in km». Чистая логика, проверяется тестами.
/// </summary>
public static class QuickCalc
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    /// <summary>Ответ для строки поиска (null — это не пример и не перевод единиц).</summary>
    public static string? Answer(string query)
    {
        string q = query.Trim();
        if (q.Length == 0) return null;
        if (Convert(q) is { } conv) return conv;
        if (Evaluate(q) is double v) return "= " + Format(v);
        return null;
    }

    /// <summary>Число для показа: «12 345,67», без хвоста из нулей.</summary>
    public static string Format(double v)
    {
        if (double.IsNaN(v) || double.IsInfinity(v)) return "не число";
        double abs = Math.Abs(v);
        if (abs != 0 && (abs >= 1e15 || abs < 1e-6)) return v.ToString("0.######E+0", Ru);
        double r = Math.Round(v, abs >= 1000 ? 2 : abs >= 1 ? 4 : 6);
        return r.ToString("#,##0.######", Ru);
    }

    // ---------- калькулятор ----------

    /// <summary>Посчитать выражение. null — это не выражение (или в нём нет ни одного действия: «2026» — не пример).</summary>
    public static double? Evaluate(string text)
    {
        string s = text.Trim().TrimStart('=').Trim().TrimEnd('=').Trim().ToLowerInvariant()
            .Replace('×', '*').Replace('·', '*').Replace('÷', '/').Replace('−', '-').Replace('–', '-')
            .Replace("**", "^");
        // «15% от 200», «15 % von 200», «15% of 200»
        Match pct = Regex.Match(s, @"^([\d\s.,]+)\s*%\s*(?:от|von|of)\s+(.+)$");
        if (pct.Success && Number(pct.Groups[1].Value) is double p && (Number(pct.Groups[2].Value) ?? Evaluate(pct.Groups[2].Value)) is double baseValue)
            return baseValue * p / 100;
        if (!Regex.IsMatch(s, @"^[\d\s.,+\-*/^%()a-zπ]+$")) return null;
        if (!Regex.IsMatch(s, @"[+\-*/^%(]|sqrt|sin|cos|tan|ln|log|abs|π|\bpi\b")) return null;
        if (!Regex.IsMatch(s, @"\d|π|\bpi\b|\be\b")) return null;
        try
        {
            var p2 = new Parser(s);
            double v = p2.Expr();
            p2.End();
            return v;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static double? Number(string s)
    {
        s = s.Replace(" ", "").Replace(' '.ToString(), "");
        // «1.234,5» и «1,234.5» не угадываем: одна запятая или точка — дробная часть
        s = s.Replace(',', '.');
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : null;
    }

    /// <summary>Разбор выражения: + - * / ^ %, скобки, функции, унарный минус.</summary>
    private sealed class Parser
    {
        private readonly string _s;
        private int _i;

        public Parser(string s) => _s = s;

        private char Peek()
        {
            while (_i < _s.Length && _s[_i] == ' ') _i++;
            return _i < _s.Length ? _s[_i] : '\0';
        }

        public void End()
        {
            if (Peek() != '\0') throw new FormatException();
        }

        public double Expr()
        {
            double v = Term();
            while (true)
            {
                char c = Peek();
                if (c == '+') { _i++; v += Term(); }
                else if (c == '-') { _i++; v -= Term(); }
                else return v;
            }
        }

        private double Term()
        {
            double v = Power();
            while (true)
            {
                char c = Peek();
                if (c == '*') { _i++; v *= Power(); }
                else if (c == '/') { _i++; v /= Power(); }
                else if (c == '(' || char.IsLetter(c) || c == 'π') v *= Power(); // «2(3+4)», «2pi»
                else return v;
            }
        }

        private double Power()
        {
            double v = Unary();
            if (Peek() == '^')
            {
                _i++;
                return Math.Pow(v, Power()); // справа налево: 2^3^2 = 2^9
            }
            return v;
        }

        private double Unary()
        {
            char c = Peek();
            if (c == '-') { _i++; return -Unary(); }
            if (c == '+') { _i++; return Unary(); }
            return Postfix();
        }

        private double Postfix()
        {
            double v = Primary();
            while (Peek() == '%')
            {
                _i++;
                v /= 100;
            }
            return v;
        }

        private double Primary()
        {
            char c = Peek();
            if (c == '(')
            {
                _i++;
                double v = Expr();
                if (Peek() != ')') throw new FormatException();
                _i++;
                return v;
            }
            if (char.IsDigit(c) || c == '.' || c == ',')
            {
                int start = _i;
                while (_i < _s.Length && (char.IsDigit(_s[_i]) || _s[_i] is '.' or ',')) _i++;
                string num = _s[start.._i].Replace(',', '.');
                if (num.Count(ch => ch == '.') > 1) throw new FormatException();
                return double.Parse(num, CultureInfo.InvariantCulture);
            }
            if (c == 'π') { _i++; return Math.PI; }
            if (char.IsLetter(c))
            {
                int start = _i;
                while (_i < _s.Length && char.IsLetter(_s[_i])) _i++;
                string name = _s[start.._i];
                switch (name)
                {
                    case "pi": return Math.PI;
                    case "e": return Math.E;
                }
                double arg = Primary();
                return name switch
                {
                    "sqrt" => Math.Sqrt(arg),
                    "sin" => Math.Sin(arg * Math.PI / 180),
                    "cos" => Math.Cos(arg * Math.PI / 180),
                    "tan" => Math.Tan(arg * Math.PI / 180),
                    "ln" => Math.Log(arg),
                    "log" => Math.Log10(arg),
                    "abs" => Math.Abs(arg),
                    _ => throw new FormatException(),
                };
            }
            throw new FormatException();
        }
    }

    // ---------- единицы ----------

    private sealed record Unit(string Kind, string Display, double Factor, string[] Exact, string[] Stems);

    private static Unit U(string kind, string display, double factor, string exact, string stems = "") =>
        new(kind, display, factor,
            exact.Split('|', StringSplitOptions.RemoveEmptyEntries),
            stems.Split('|', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Единицы: короткие обозначения — только точно, полные слова — по началу (любой падеж: «километрах», «Meilen»).</summary>
    private static readonly Unit[] Units =
    {
        U("len", "мм", 0.001, "мм|mm", "миллиметр|millimeter|millimetre"),
        U("len", "см", 0.01, "см|cm", "сантиметр|zentimeter|centimeter|centimetre"),
        U("len", "м", 1, "м|m", "метр|meter|metre"),
        U("len", "км", 1000, "км|km", "километр|kilometer|kilometre"),
        U("len", "дюйм.", 0.0254, "in|\"|дюйм", "дюйм|inch|zoll"),
        U("len", "фут.", 0.3048, "ft|фут", "фут|foot|feet|fuß|fuss"),
        U("len", "ярд.", 0.9144, "yd", "ярд|yard"),
        U("len", "мили", 1609.344, "mi", "мил|mile|meile"),
        U("len", "мор. мили", 1852, "nmi", "морск|seemeile|nautical"),

        U("mass", "мг", 1e-6, "мг|mg", "миллиграмм|milligramm|milligram"),
        U("mass", "г", 0.001, "г|g|гр", "грамм|gramm|gram"),
        U("mass", "кг", 1, "кг|kg", "килограмм|kilogramm|kilogram|кило"),
        U("mass", "т", 1000, "т|t", "тонн|tonne|ton"),
        U("mass", "фунт.", 0.45359237, "lb|lbs", "фунт|pound|pfund"),
        U("mass", "унц.", 0.028349523125, "oz", "унци|ounce|unze"),

        U("vol", "мл", 0.001, "мл|ml", "миллилитр|milliliter|millilitre"),
        U("vol", "л", 1, "л|l", "литр|liter|litre"),
        U("vol", "гал.", 3.785411784, "gal", "галлон|gallon|gallone"),

        U("speed", "м/с", 1, "м/с|m/s", ""),
        U("speed", "км/ч", 1 / 3.6, "км/ч|km/h|kmh|кмч", ""),
        U("speed", "миль/ч", 0.44704, "mph|миль/ч", ""),
        U("speed", "уз.", 0.514444, "kn|kt", "узл|узел|knot|knoten"),

        U("data", "Б", 1, "б|b", "байт|byte"),
        U("data", "КБ", 1024, "кб|kb", "килобайт|kilobyte"),
        U("data", "МБ", 1024d * 1024, "мб|mb", "мегабайт|megabyte"),
        U("data", "ГБ", 1024d * 1024 * 1024, "гб|gb", "гигабайт|gigabyte"),
        U("data", "ТБ", 1024d * 1024 * 1024 * 1024, "тб|tb", "терабайт|terabyte"),

        U("time", "с", 1, "с|s|сек|sec", "секунд|sekunde|second"),
        U("time", "мин", 60, "мин|min", "минут|minute"),
        U("time", "ч", 3600, "ч|h|час", "час|stunde|hour"),
        U("time", "сут", 86400, "d|сут", "день|дня|дней|сутк|сутки|tag|tage|day"),
        U("time", "нед", 604800, "нед", "недел|woche|week"),

        U("area", "м²", 1, "м²|м2|m²|m2|кв м|кв.м", ""),
        U("area", "км²", 1e6, "км²|км2|km²|km2", ""),
        U("area", "сот.", 100, "сот", "сотк|соток"),
        U("area", "га", 1e4, "га|ha", "гектар|hektar|hectare"),
        U("area", "акр.", 4046.8564224, "ac", "акр|acre|acres"),

        U("temp", "°C", 1, "c|°c|°с|с°|ц", "цельси|celsius|grad celsius"),
        U("temp", "°F", 1, "f|°f|ф", "фаренгейт|fahrenheit"),
        U("temp", "K", 1, "k|к", "кельвин|kelvin"),
    };

    private static Unit? FindUnit(string word, bool target)
    {
        string w = word.Trim().TrimEnd('.', '?', '!').ToLowerInvariant().Replace('ё', 'е');
        w = Regex.Replace(w, @"^(?:градус\w*\s+)", ""); // «градусов цельсия»
        if (w.Length == 0) return null;
        foreach (Unit u in Units)
            if (u.Exact.Contains(w)) return u;
        foreach (Unit u in Units)
            foreach (string stem in u.Stems)
                if (w.StartsWith(stem, StringComparison.Ordinal) && w.Length - stem.Length <= 4) return u;
        return null;
    }

    /// <summary>«5 км в милях», «10 kg in lb», «100 F to C», «3 Meilen nach km». null — не перевод единиц.</summary>
    public static string? Convert(string text)
    {
        string s = text.Trim().ToLowerInvariant().Replace('ё', 'е');
        Match m = Regex.Match(s, @"^(-?[\d\s.,]+)\s*(.+?)\s+(?:в|во|to|in|into|nach|=|->|→)\s+(.+)$");
        if (!m.Success) return null;
        if (Number(m.Groups[1].Value) is not double value) return null;
        Unit? from = FindUnit(m.Groups[2].Value, false), to = FindUnit(m.Groups[3].Value, true);
        if (from == null || to == null || from.Kind != to.Kind) return null;
        double result = from.Kind == "temp" ? Temperature(value, from.Display, to.Display) : value * from.Factor / to.Factor;
        return $"{Format(value)} {from.Display} = {Format(result)} {to.Display}";
    }

    private static double Temperature(double v, string from, string to)
    {
        double c = from switch { "°F" => (v - 32) * 5 / 9, "K" => v - 273.15, _ => v };
        return to switch { "°F" => c * 9 / 5 + 32, "K" => c + 273.15, _ => c };
    }
}
