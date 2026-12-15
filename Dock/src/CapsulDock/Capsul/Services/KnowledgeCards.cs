using System;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace WikarIsland.Services;

/// <summary>
/// Хаб карточек знаний: мозг открывает карточку инструментом show_card, Капс-экран её показывает.
/// События приходят в потоке интерфейса.
/// </summary>
public static class KnowledgeCards
{
    public static KnowledgeCard? Current { get; private set; }
    public static event Action<KnowledgeCard>? Shown;
    public static event Action<KnowledgeCard>? Updated;
    public static event Action? Closed;

    /// <summary>Виден ли Капс-экран (подставляет окно экрана при старте).</summary>
    public static Func<bool> ScreenVisible = () => false;

    internal static void Show(KnowledgeCard card) => OnUi(() =>
    {
        Current = card;
        Shown?.Invoke(card);
    });

    internal static void AddFollowUp(KnowledgeCard card, string answer) => OnUi(() =>
    {
        if (!ReferenceEquals(Current, card)) return;
        card.FollowUps.Add(answer);
        Updated?.Invoke(card);
    });

    /// <summary>Закрыть открытую карточку («хватит», конец разговора, крестик).</summary>
    public static void Close() => OnUi(() =>
    {
        if (Current == null) return;
        Current = null;
        Closed?.Invoke();
    });

    private static void OnUi(Action a)
    {
        var d = System.Windows.Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess()) a();
        else d.BeginInvoke(a);
    }
}

public sealed partial class AssistantService
{
    private static readonly HttpClient WikiHttp = CreateWikiHttp();

    private static HttpClient CreateWikiHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        string ver = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0";
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"CapsulDock/{ver} (github.com/Wikaar/Capsul-Dock)");
        return http;
    }

    /// <summary>show_card: карточка из русской Википедии на Капс-экран и короткий текст для голоса.</summary>
    private static async Task<string> ShowCardToolAsync(JsonObject args)
    {
        string query = (args["query"]?.ToString() ?? "").Trim();
        bool followUp = args["follow_up"]?.GetValueKind() == System.Text.Json.JsonValueKind.True
                        || string.Equals(args["follow_up"]?.ToString(), "true", StringComparison.OrdinalIgnoreCase);
        string answer = (args["answer"]?.ToString() ?? "").Trim();

        KnowledgeCard? open = KnowledgeCards.Current;
        if (followUp && open != null)
        {
            if (answer.Length == 0) return "Передай ответ на уточнение в answer.";
            KnowledgeCards.AddFollowUp(open, answer);
            return "Добавлено в карточку. Ответь голосом коротко.";
        }
        if (query.Length == 0) return "Не понял, про что карточка — передай query.";

        KnowledgeCard? card = await FindCardAsync(query);
        if (card == null)
        {
            // статьи нет — карточка из ответа мозга, без картинки
            KnowledgeCard? own = KnowledgeCardParser.FromAnswer(query, answer);
            if (own == null)
                return "Статьи в Википедии нет. Вызови show_card ещё раз с тем же query, follow_up=false и своим ответом в answer " +
                       "(2–3 предложения), потом скажи этот ответ голосом.";
            if (!KnowledgeCards.ScreenVisible())
            {
                KnowledgeCards.Close(); // новая тема — старая скрытая карточка больше не про то
                return "Статьи нет — скажи свой ответ голосом коротко.";
            }
            KnowledgeCards.Show(own);
            return "Карточка из твоего ответа открыта. Скажи его голосом коротко.";
        }

        string speak = KnowledgeCardParser.SpeakText(card.Extract);
        if (KnowledgeCards.ScreenVisible())
        {
            KnowledgeCards.Show(card);
            return "Карточка открыта. Прочитай вслух, своими словами не дополняй: " + speak;
        }
        // экран не виден: новая тема — закрываем старую карточку, чтобы уточнения не попали в неё
        KnowledgeCards.Close();
        return "Прочитай вслух, своими словами не дополняй: " + speak;
    }

    /// <summary>Сначала статья с таким названием; нет или неоднозначность — поиск, первая обычная статья.</summary>
    private static async Task<KnowledgeCard?> FindCardAsync(string query)
    {
        KnowledgeCard? card = await SummaryAsync(query);
        if (card != null) return card;
        string? json = await GetWikiAsync("https://ru.wikipedia.org/w/rest.php/v1/search/page?limit=5&q=" + Uri.EscapeDataString(query));
        if (json == null) return null;
        foreach (string key in KnowledgeCardParser.SearchTitles(json))
        {
            if (string.Equals(key.Replace('_', ' '), query, StringComparison.OrdinalIgnoreCase)) continue; // уже пробовали
            card = await SummaryAsync(key);
            if (card != null) return card;
        }
        return null;
    }

    private static async Task<KnowledgeCard?> SummaryAsync(string title)
    {
        string? json = await GetWikiAsync("https://ru.wikipedia.org/api/rest_v1/page/summary/" + Uri.EscapeDataString(title.Replace(' ', '_')));
        return json == null ? null : KnowledgeCardParser.ParseSummary(json);
    }

    private static async Task<string?> GetWikiAsync(string url)
    {
        try
        {
            using HttpResponseMessage r = await WikiHttp.GetAsync(url);
            if (r.StatusCode == HttpStatusCode.NotFound || !r.IsSuccessStatusCode) return null;
            return await r.Content.ReadAsStringAsync();
        }
        catch (Exception ex)
        {
            App.LogVoice("  Википедия: " + ex.Message);
            return null;
        }
    }
}
