using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DesktopChatbot.Core.Abstractions;
using DesktopChatbot.Core.Models;

namespace DesktopChatbot.Adapters.OpenAI;

/// <summary>
/// Chat service adapter for OpenAI-compatible APIs (OpenAI, Azure OpenAI, local models, etc.).
/// Supports streaming via Server-Sent Events.
/// </summary>
public class OpenAIChatService : IChatService
{
    public string ProviderName => "openai";

    private readonly HttpClient _httpClient;

    public OpenAIChatService(HttpClient? httpClient = null)
    {
        _httpClient = httpClient ?? new HttpClient();
    }

    public async Task<string> SendChatAsync(
        IReadOnlyList<ChatMessage> messages,
        ChatOptions options,
        Func<string, Task> onDelta,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(options.ApiBaseUrl))
            throw new InvalidOperationException("API base URL is not configured.");
        if (string.IsNullOrEmpty(options.ApiKey))
            throw new InvalidOperationException("API key is not configured.");

        var requestUri = options.ApiBaseUrl!.TrimEnd('/') + "/chat/completions";

        var requestBody = new
        {
            model = options.ModelName,
            messages = messages.Select(m => new { role = m.Role.ToString().ToLower(), content = m.Content }),
            stream = true,
            temperature = options.Temperature,
            max_tokens = options.MaxTokens
        };

        var json = JsonSerializer.Serialize(requestBody, new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, requestUri);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", options.ApiKey);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        response.EnsureSuccessStatusCode();

        using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);

        var fullText = new StringBuilder();

        while (!reader.EndOfStream)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var line = await reader.ReadLineAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(line))
                continue;

            if (!line.StartsWith("data: "))
                continue;

            var data = line.Substring("data: ".Length).Trim();
            if (data == "[DONE]")
                break;

            try
            {
                using var doc = JsonDocument.Parse(data);
                var delta = doc.RootElement
                    .GetProperty("choices")[0]
                    .GetProperty("delta")
                    .GetProperty("content");

                if (delta.ValueKind == JsonValueKind.String)
                {
                    var text = delta.GetString() ?? string.Empty;
                    if (!string.IsNullOrEmpty(text))
                    {
                        fullText.Append(text);
                        await onDelta(text);
                    }
                }
            }
            catch (KeyNotFoundException)
            {
                // content may not be present in some delta events (e.g. role only)
            }
            catch (Exception)
            {
                // ignore malformed chunks
            }
        }

        return fullText.ToString();
    }

    public async Task<bool> TestConnectionAsync(ChatOptions options, CancellationToken cancellationToken)
    {
        try
        {
            if (string.IsNullOrEmpty(options.ApiBaseUrl) || string.IsNullOrEmpty(options.ApiKey))
                return false;

            var testMessages = new[]
            {
                new ChatMessage { Role = ChatRole.User, Content = "Hi" }
            };

            var testOptions = new ChatOptions
            {
                ProviderName = options.ProviderName,
                ModelName = options.ModelName,
                ApiBaseUrl = options.ApiBaseUrl,
                ApiKey = options.ApiKey,
                Temperature = options.Temperature,
                MaxTokens = 5
            };

            var received = false;
            await SendChatAsync(testMessages, testOptions, _ =>
            {
                received = true;
                return Task.CompletedTask;
            }, cancellationToken);

            return received;
        }
        catch
        {
            return false;
        }
    }
}
