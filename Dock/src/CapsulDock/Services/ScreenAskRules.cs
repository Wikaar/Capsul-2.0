using System;
using System.Collections.Generic;
using System.Text;

namespace CapsulDock.Services;

/// <summary>Чистая логика «Что у меня на экране?»: что снимать, какой вопрос задать, как резать ответ на фразы.</summary>
public static class ScreenAskRules
{
    public const string DefaultQuestion =
        "Что у меня на экране? Коротко скажи главное. Если видно ошибку, вопрос или задание — ответь на него.";

    /// <summary>Снимать весь монитор, а не только активное окно: так сказали или так стоит в настройках.</summary>
    public static bool WholeMonitor(string phrase, bool settingWholeMonitor)
    {
        string p = (phrase ?? "").ToLowerInvariant();
        if (p.Contains("окн")) return false; // «что в этом окне»
        if (p.Contains("весь экран") || p.Contains("всем экране") || p.Contains("мониторе") || p.Contains("монитор")) return true;
        return settingWholeMonitor;
    }

    /// <summary>
    /// Вопрос к снимку: то, что сказано после шаблона («посмотри на экран и скажи, где ошибка» → «скажи, где ошибка»).
    /// Пусто — вопрос по умолчанию.
    /// </summary>
    public static string Question(string rest)
    {
        string q = (rest ?? "").Trim().TrimStart(',', ' ');
        foreach (string lead in new[] { "и ", "а ", "пожалуйста ", "мне " })
            if (q.StartsWith(lead, StringComparison.OrdinalIgnoreCase)) q = q[lead.Length..].Trim();
        if (q.Length < 3) return DefaultQuestion;
        return char.ToUpper(q[0]) + q[1..] + (q.EndsWith('?') || q.EndsWith('.') ? "" : "?");
    }

    /// <summary>Размер, чтобы длинная сторона была не больше max (снимок 4K модели не нужен).</summary>
    public static (int W, int H) Fit(int w, int h, int max)
    {
        if (w <= 0 || h <= 0) return (0, 0);
        int longSide = Math.Max(w, h);
        if (longSide <= max) return (w, h);
        double k = max / (double)longSide;
        return (Math.Max(1, (int)Math.Round(w * k)), Math.Max(1, (int)Math.Round(h * k)));
    }

    /// <summary>Режет поток текста на законченные фразы для голоса.</summary>
    public sealed class Sentences
    {
        private readonly StringBuilder _buf = new();

        /// <summary>Добавить кусок, вернуть законченные фразы.</summary>
        public List<string> Push(string piece)
        {
            _buf.Append(piece);
            var done = new List<string>();
            while (true)
            {
                string s = _buf.ToString();
                int cut = -1;
                for (int i = 0; i < s.Length - 1; i++)
                    if ((s[i] is '.' or '!' or '?' or '…' or '\n') && char.IsWhiteSpace(s[i + 1]) && i >= 12)
                    {
                        cut = i + 1;
                        break;
                    }
                if (cut < 0) break;
                string sentence = s[..cut].Trim();
                _buf.Remove(0, cut);
                if (sentence.Length > 0) done.Add(sentence);
            }
            return done;
        }

        /// <summary>Остаток после конца ответа.</summary>
        public string Flush()
        {
            string rest = _buf.ToString().Trim();
            _buf.Clear();
            return rest;
        }
    }
}
