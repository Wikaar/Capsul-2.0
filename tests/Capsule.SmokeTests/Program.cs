using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Reflection;
using Capsule.AI;
using Capsule.Agents;
using Capsule.Core;
using Capsule.Memory;
using Capsule.Voice;
using Capsule.Monitor;
using Capsule.Infrastructure;

internal static class Program
{
    private static async Task Main()
    {
        await ConversationStoreRoundTrip();
        WindowsSecretProtection();
        await ProviderSuccess();
        await ProviderError();
        await ProviderToolCalling();
        await WindowsSystemMonitorCapture();
        ProviderRegistryLookup();
        CodexProviderIdentity();
        CodexAppServerUsesUtf8();
        AgentToolRegistryExecution();
        PersonalVoiceDictionaryNormalization();
        WakeWordPhraseValidation();
        FishAudioVoiceIdParsing();
        await ApplicationCloseRejectsEmptyName();
        Console.WriteLine("All Capsule smoke tests passed.");
    }

    private static async Task ConversationStoreRoundTrip()
    {
        var root = Path.Combine(Path.GetTempPath(), "CapsuleSmoke", Guid.NewGuid().ToString("N"));
        var file = Path.Combine(root, "conversations.json");
        try
        {
            var store = new ConversationStore(file);
            var expected = new[]
            {
                new ChatMessage("user", "Привет, Capsule — ёжик 🦊", DateTimeOffset.UtcNow),
                new ChatMessage("assistant", "Здравствуйте. Готово.", DateTimeOffset.UtcNow),
                new ChatMessage("assistant", "", DateTimeOffset.UtcNow,
                    ToolCalls: new[] { new ChatToolCall("call-1", "get_local_time", "{}") }),
                new ChatMessage("tool", """{"localTime":"test"}""", DateTimeOffset.UtcNow,
                    Name: "get_local_time", ToolCallId: "call-1")
            };
            await store.SaveAsync(expected);
            var actual = await store.LoadAsync();
            Assert(actual.Count == 4, "Conversation store should restore all messages.");
            Assert(actual[0].Role == "user" && actual[0].Content == "Привет, Capsule — ёжик 🦊",
                "Conversation store should preserve UTF-8 Cyrillic and emoji content.");
            var raw = await File.ReadAllTextAsync(file, System.Text.Encoding.UTF8);
            Assert(raw.Contains("Привет", StringComparison.Ordinal), "Conversation JSON should remain readable UTF-8.");
            Assert(actual[1].Role == "assistant", "Conversation store should preserve message order.");
            Assert(actual[2].ToolCalls is { Count: 1 } calls && calls[0].Id == "call-1",
                "Conversation store should preserve assistant tool calls.");
            Assert(actual[3].Role == "tool" && actual[3].ToolCallId == "call-1" && actual[3].Name == "get_local_time",
                "Conversation store should preserve tool response metadata.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static void WindowsSecretProtection()
    {
        const string secret = "fish-audio-secret-ключ";
        var protectedValue = WindowsSecretProtector.Protect(secret);
        Assert(!protectedValue.Contains(secret, StringComparison.Ordinal), "Protected secrets must not be stored as plaintext.");
        Assert(WindowsSecretProtector.Unprotect(protectedValue) == secret, "Windows DPAPI should round-trip a stored secret.");
    }

    private static async Task ProviderSuccess()
    {
        using var client = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"choices":[{"message":{"content":"Capsule online"}}]}""",
                    Encoding.UTF8, "application/json")
            }));
        var provider = new OpenAiCompatibleProvider("Test", "https://example.test/v1", "test-model", httpClient: client);
        var response = await provider.CompleteAsync(new ChatRequest(
            new[] { new ChatMessage("user", "ping", DateTimeOffset.UtcNow) }));
        Assert(response.Text == "Capsule online", "Provider should parse the assistant response.");
        Assert(response.Provider == "Test" && response.Model == "test-model",
            "Provider response should include provider and model metadata.");
    }

    private static async Task ProviderError()
    {
        using var client = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = new StringContent("service unavailable")
            }));
        var provider = new OpenAiCompatibleProvider("Test", "https://example.test/v1", "test-model", httpClient: client);
        try
        {
            await provider.CompleteAsync(new ChatRequest(Array.Empty<ChatMessage>()));
            throw new InvalidOperationException("Provider should throw for HTTP error responses.");
        }
        catch (HttpRequestException ex)
        {
            Assert(ex.StatusCode == HttpStatusCode.ServiceUnavailable,
                "Provider exception should preserve the HTTP status code.");
        }
    }

    private static async Task ProviderToolCalling()
    {
        string? sentBody = null;
        using var client = new HttpClient(new StubHandler(request =>
        {
            sentBody = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"choices":[{"message":{"content":null,"tool_calls":[{"id":"call-1","type":"function","function":{"name":"get_local_time","arguments":"{}"}}]}}]}""",
                    Encoding.UTF8, "application/json")
            };
        }));
        var provider = new OpenAiCompatibleProvider("Test", "https://example.test/v1", "test-model", httpClient: client);
        var tools = new[] { new ChatToolDefinition("get_local_time", "Gets local time", """{"type":"object","properties":{}}""") };
        var messages = new[]
        {
            new ChatMessage("assistant", "", DateTimeOffset.UtcNow,
                ToolCalls: new[] { new ChatToolCall("call-prev", "get_app_info", "{}") }),
            new ChatMessage("tool", """{"version":"2.0"}""", DateTimeOffset.UtcNow,
                Name: "get_app_info", ToolCallId: "call-prev")
        };
        var response = await provider.CompleteAsync(new ChatRequest(messages, "system", tools));
        var toolCalls = response.ToolCalls ?? throw new InvalidOperationException("Provider should return function tool calls.");
        Assert(toolCalls.Count == 1, "Provider should parse function tool calls.");
        Assert(toolCalls.Single().Name == "get_local_time" && toolCalls.Single().Id == "call-1",
            "Provider should preserve tool call name and ID.");
        Assert(sentBody is not null && sentBody.Contains("tools") &&
            sentBody.Contains("tool_call_id") &&
            sentBody.Contains("tool_calls"),
            "Provider should serialize tool definitions and tool result history.");
    }

    private static async Task WindowsSystemMonitorCapture()
    {
        var monitor = new WindowsSystemMonitor();
        var snapshot = await monitor.CaptureAsync();
        Assert(snapshot.MemoryTotalBytes is > 0 && snapshot.MemoryUsedBytes is >= 0,
            "Windows monitor should report physical memory values.");
    }

    private static void ProviderRegistryLookup()
    {
        var registry = new ProviderRegistry();
        var provider = new OpenAiCompatibleProvider("Local", "http://localhost:11434/v1", "test");
        registry.Add(provider);
        Assert(ReferenceEquals(registry.GetRequired("local"), provider),
            "Provider registry lookup should be case-insensitive.");
    }

    private static void CodexProviderIdentity()
    {
        var provider = new CodexAppServerProvider();
        Assert(provider.Name.Contains("Codex", StringComparison.Ordinal),
            "Codex App Server provider should identify itself as the Codex brain.");
        provider.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private static void CodexAppServerUsesUtf8()
    {
        var factory = typeof(CodexAppServerProvider).GetMethod("CreateStartInfo", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("Codex process configuration was not found.");
        var startInfo = (System.Diagnostics.ProcessStartInfo)factory.Invoke(null, null)!;
        Assert(startInfo.StandardInputEncoding?.CodePage == Encoding.UTF8.CodePage &&
            startInfo.StandardOutputEncoding?.CodePage == Encoding.UTF8.CodePage &&
            startInfo.StandardErrorEncoding?.CodePage == Encoding.UTF8.CodePage,
            "Codex App Server redirected streams should use UTF-8 to preserve Cyrillic text.");
    }

    private static void AgentToolRegistryExecution()
    {
        var registry = new AgentToolRegistry();
        registry.Register(new AgentTool("echo", "Returns its input", (input, _) => Task.FromResult(input)));
        var result = registry.ExecuteAsync("ECHO", "safe test").GetAwaiter().GetResult();
        Assert(result == "safe test", "Agent tool registry should execute registered tools case-insensitively.");

        try
        {
            registry.ExecuteAsync("missing", "").GetAwaiter().GetResult();
            throw new InvalidOperationException("Unknown agent tools must be rejected.");
        }
        catch (KeyNotFoundException) { }
    }


    private static void PersonalVoiceDictionaryNormalization()
    {
        var dictionary = new PersonalVoiceDictionary();
        dictionary.Set("вандерер", "Wanderer");
        dictionary.Set("дискорд", "Discord");
        var normalized = dictionary.Normalize("Открой в Дискорд сервер Вандерер");
        Assert(normalized == "Открой в Discord сервер Wanderer",
            "Personal voice dictionary should normalize spoken aliases while preserving the command.");
        Assert(dictionary.Remove("вандерер"), "Personal voice dictionary should remove an alias.");
        Assert(dictionary.Normalize("Вандерер") == "Вандерер",
            "Removed aliases should no longer be normalized.");
    }


    private static void WakeWordPhraseValidation()
    {
        Assert(WindowsSpeechInputService.SupportedCultures.SequenceEqual(new[] { "ru-RU", "en-US" }),
            "Vosk should provide Russian by default and English as the alternate local model.");
        Assert(WindowsSpeechInputService.ValidateWakePhrase(" Jarvis ") == "Jarvis",
            "Wake phrase input should be trimmed before creating the Vosk grammar.");
        Assert(WindowsSpeechInputService.GetWakePhraseAlternatives("Jarvis", "ru-RU").Contains("джарвис"),
            "English wake phrases should include their Russian acoustic form for the Russian Vosk model.");
        Assert(WindowsSpeechInputService.GetWakePhraseAlternatives("Capsule", "ru-RU").Contains("капсула"),
            "Capsule should be recognized as Капсула by the Russian Vosk model.");
        Assert(WindowsSpeechInputService.RemoveWakePhrase("Капсула, открой дверь", "Капсула", "ru-RU") == "открой дверь",
            "Wake activation should preserve a command spoken in the same phrase.");
        Assert(WindowsSpeechInputService.RemoveWakePhrase("Открой окно", "Капсула", "ru-RU") == "Открой окно",
            "Wake activation should preserve a command when it contains no wake phrase.");
        Assert(WindowsSpeechInputService.GetWakePhraseAlternatives("Jarvis", "en-US").SequenceEqual(new[] { "Jarvis" }),
            "English Vosk wake grammar should remain unchanged.");
        Assert(WindowsSpeechInputService.ValidateWakePhrase("Капсула") == "Капсула",
            "Vosk wake phrases should support Cyrillic text.");
        foreach (var heard in new[] { "капсула", "капсулу открой браузер", "эй капсуле", "капсулы", "кап сула привет", "Капсула!" })
            Assert(WindowsSpeechInputService.ContainsWakePhrase(heard, "Капсула", "ru-RU"),
                $"The assistant should respond to its name when Vosk hears '{heard}'.");
        foreach (var heard in new[] { "капуста", "открой окно", "кап", "касса" })
            Assert(!WindowsSpeechInputService.ContainsWakePhrase(heard, "Капсула", "ru-RU"),
                $"'{heard}' must not wake the assistant.");
        Assert(WindowsSpeechInputService.RemoveWakePhrase("капсулу открой браузер", "Капсула", "ru-RU") == "открой браузер",
            "An inflected name should be removed from the command.");
        Assert(WindowsSpeechInputService.RemoveWakePhrase("кап сула который час", "Капсула", "ru-RU") == "который час",
            "A name split by the recognizer should be removed from the command.");
        Assert(WindowsSpeechInputService.ContainsWakePhrase("hey capsule what time is it", "Капсула", "en-US"),
            "The English model should wake on the Latin form of the Russian name.");
        Assert(WindowsSpeechInputService.ContainsWakePhrase("джарвис", "Jarvis", "ru-RU"),
            "Latin names should wake through the Russian model.");
        Assert(WindowsSpeechInputService.ContainsWakePhrase("окей джарвис включи музыку", "Окей Джарвис", "ru-RU"),
            "Multi-word wake phrases should be matched.");
        try
        {
            WindowsSpeechInputService.ValidateWakePhrase("   ");
            throw new InvalidOperationException("An empty wake phrase must be rejected.");
        }
        catch (ArgumentException) { }
        try
        {
            WindowsSpeechInputService.ValidateWakePhrase(new string('x', 65));
            throw new InvalidOperationException("A wake phrase longer than 64 characters must be rejected.");
        }
        catch (ArgumentOutOfRangeException) { }
    }

    private static async Task ApplicationCloseRejectsEmptyName()
    {
        // ".exe" has an empty file name; matching "" would request closure of every visible window.
        var result = await new WindowsApplicationControl().CloseAsync(".exe");
        Assert(result.Contains("\"invalid_name\"", StringComparison.Ordinal),
            "Closing an application with an empty name must not match any window.");
    }

    private static void FishAudioVoiceIdParsing()
    {
        Assert(FishAudioProvider.ExtractVoiceId("https://fish.audio/m/voice-123/") == "voice-123",
            "Fish Audio share URLs should resolve to their voice ID.");
        Assert(FishAudioProvider.ExtractVoiceId("https://fish.audio/?modelId=voice-456") == "voice-456",
            "Fish Audio modelId query strings should resolve to their voice ID.");
        Assert(FishAudioProvider.ExtractVoiceId("plain-voice-id") == "plain-voice-id",
            "Plain Fish Audio voice IDs should remain unchanged.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("SMOKE TEST FAILED: " + message);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responseFactory(request));
    }
}

