using System.Net;
using System.Net.Http;
using System.Text;
using Capsule.AI;
using Capsule.Agents;
using Capsule.Core;
using Capsule.Memory;
using Capsule.Voice;

internal static class Program
{
    private static async Task Main()
    {
        await ConversationStoreRoundTrip();
        await ProviderSuccess();
        await ProviderError();
        ProviderRegistryLookup();
        AgentToolRegistryExecution();
        FishAudioVoiceIdParsing();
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
                new ChatMessage("user", "Hello Capsule", DateTimeOffset.UtcNow),
                new ChatMessage("assistant", "Hello. Ready.", DateTimeOffset.UtcNow)
            };
            await store.SaveAsync(expected);
            var actual = await store.LoadAsync();
            Assert(actual.Count == 2, "Conversation store should restore both messages.");
            Assert(actual[0].Role == "user" && actual[0].Content == "Hello Capsule",
                "Conversation store should preserve role and content.");
            Assert(actual[1].Role == "assistant", "Conversation store should preserve message order.");
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static async Task ProviderSuccess()
    {
        using var client = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\\"choices\\":[{\\"message\\":{\\"content\\":\\"Capsule online\\"}}]}",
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

    private static void ProviderRegistryLookup()
    {
        var registry = new ProviderRegistry();
        var provider = new OpenAiCompatibleProvider("Local", "http://localhost:11434/v1", "test");
        registry.Add(provider);
        Assert(ReferenceEquals(registry.GetRequired("local"), provider),
            "Provider registry lookup should be case-insensitive.");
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
