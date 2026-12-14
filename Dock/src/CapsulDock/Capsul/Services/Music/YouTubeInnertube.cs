using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace WikarIsland.Services;

/// <summary>
/// Общее для YouTube Music и YouTube (видео): переход на страницу с ожиданием и запросы к внутреннему API сайта
/// (youtubei/v1) изнутри открытой страницы — с её cookies. Раньше этот код был скопирован в оба провайдера.
/// </summary>
internal sealed class YouTubeInnertube
{
    private readonly Dictionary<int, TaskCompletionSource<string>> _pending = new();
    private readonly string _site;
    private int _nextId;

    /// <param name="site">Как называть сайт в ошибках: «YouTube Music», «YouTube».</param>
    public YouTubeInnertube(string site) => _site = site;

    /// <summary>Открыть адрес и дождаться загрузки (не дольше 20 секунд).</summary>
    public static Task NavigateAsync(CoreWebView2 core, string url)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Done(object? s, CoreWebView2NavigationCompletedEventArgs e)
        {
            core.NavigationCompleted -= Done;
            tcs.TrySetResult();
        }
        core.NavigationCompleted += Done;
        core.Navigate(url);
        return Task.WhenAny(tcs.Task, Task.Delay(20000));
    }

    /// <summary>Запрос к внутреннему API сайта изнутри страницы; ответ приходит сообщением страницы (см. <see cref="TryComplete"/>).</summary>
    public async Task<JsonNode?> CallAsync(CoreWebView2 core, string endpoint, Dictionary<string, object> payload, CancellationToken ct)
    {
        int id = ++_nextId;
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        string js =
            "(async()=>{try{const b=" + JsonSerializer.Serialize(payload) + ";b.context=ytcfg.get('INNERTUBE_CONTEXT');" +
            "const r=await fetch('/youtubei/v1/" + Uri.EscapeDataString(endpoint).Replace("%2F", "/") + "?prettyPrint=false',{method:'POST',credentials:'include'," +
            "headers:{'Content-Type':'application/json'},body:JSON.stringify(b)});" +
            "chrome.webview.postMessage(JSON.stringify({id:" + id + ",ok:r.ok,body:await r.text()}));}" +
            "catch(e){chrome.webview.postMessage(JSON.stringify({id:" + id + ",ok:false,body:String(e)}));}})();";
        await core.ExecuteScriptAsync(js);
        Task finished = await Task.WhenAny(tcs.Task, Task.Delay(15000, ct));
        if (finished != tcs.Task)
        {
            _pending.Remove(id);
            ct.ThrowIfCancellationRequested();
            throw new MusicException(_site + " не ответил.");
        }
        return JsonNode.Parse(await tcs.Task);
    }

    /// <summary>
    /// Сообщение страницы — ответ на наш запрос? Тогда завершает его и возвращает true.
    /// Сообщения не с youtube.com (например, из рекламного фрейма) не принимаются.
    /// </summary>
    public bool TryComplete(JsonNode? message, string source)
    {
        if (!FromYouTube(source)) return false;
        int id = (int?)message?["id"] ?? -1;
        if (!_pending.Remove(id, out TaskCompletionSource<string>? tcs)) return false;
        if ((bool?)message?["ok"] == true) tcs.TrySetResult(message?["body"]?.ToString() ?? "");
        else tcs.TrySetException(new MusicException(_site + ": ошибка запроса."));
        return true;
    }

    /// <summary>Адрес на youtube.com или его поддомене (music., www., m.).</summary>
    public static bool FromYouTube(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? u) && u.Scheme == Uri.UriSchemeHttps
        && (u.Host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Все объекты под ключом <paramref name="key"/> где угодно в ответе.</summary>
    public static void Walk(JsonNode? node, string key, List<JsonNode> found)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (KeyValuePair<string, JsonNode?> kv in o)
                {
                    if (kv.Key == key && kv.Value != null) found.Add(kv.Value);
                    else Walk(kv.Value, key, found);
                }
                break;
            case JsonArray a:
                foreach (JsonNode? x in a) Walk(x, key, found);
                break;
        }
    }
}
