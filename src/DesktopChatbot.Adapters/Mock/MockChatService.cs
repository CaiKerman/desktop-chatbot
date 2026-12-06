using DesktopChatbot.Core.Abstractions;
using DesktopChatbot.Core.Models;

namespace DesktopChatbot.Adapters.Mock;

/// <summary>
/// Mock chat service for development and testing.
/// Supports configurable streaming, delays, errors, and late events.
/// </summary>
public class MockChatService : IChatService
{
    public string ProviderName => "mock";

    /// <summary>
    /// Delay in milliseconds between streaming chunks.
    /// </summary>
    public int ChunkDelayMs { get; set; } = 100;

    /// <summary>
    /// Size of each text chunk in characters.
    /// </summary>
    public int ChunkSize { get; set; } = 5;

    /// <summary>
    /// If set, the mock will throw this exception after the specified progress.
    /// </summary>
    public Exception? SimulatedError { get; set; }

    /// <summary>
    /// If SimulatedError is set, throw after this fraction of the response (0.0 - 1.0).
    /// </summary>
    public double ErrorAtProgress { get; set; } = 0.5;

    /// <summary>
    /// Extra delay before the response starts (simulates network latency).
    /// </summary>
    public int InitialDelayMs { get; set; } = 0;

    /// <summary>
    /// Fixed response text. If null, generates an echo response.
    /// </summary>
    public string? FixedResponse { get; set; }

    /// <summary>
    /// If true, the response ignores cancellation and continues to completion,
    /// simulating a late-arriving response from a server that doesn't support cancellation.
    /// </summary>
    public bool IgnoreCancellation { get; set; } = false;

    public async Task<string> SendChatAsync(
        IReadOnlyList<ChatMessage> messages,
        ChatOptions options,
        Func<string, Task> onDelta,
        CancellationToken cancellationToken)
    {
        // Initial delay
        if (InitialDelayMs > 0)
        {
            await Task.Delay(InitialDelayMs, IgnoreCancellation ? CancellationToken.None : cancellationToken);
        }

        var lastUserMessage = messages.LastOrDefault(m => m.Role == ChatRole.User);
        var responseText = FixedResponse ?? GenerateEchoResponse(lastUserMessage?.Content ?? "");

        var totalChunks = (int)Math.Ceiling((double)responseText.Length / ChunkSize);
        var errorChunk = SimulatedError != null ? (int)(totalChunks * ErrorAtProgress) : -1;

        var fullText = string.Empty;

        for (int i = 0; i < totalChunks; i++)
        {
            var token = IgnoreCancellation ? CancellationToken.None : cancellationToken;
            await Task.Delay(ChunkDelayMs, token);

            // Check for simulated error
            if (SimulatedError != null && i == errorChunk)
            {
                throw SimulatedError;
            }

            var start = i * ChunkSize;
            var length = Math.Min(ChunkSize, responseText.Length - start);
            var chunk = responseText.Substring(start, length);

            fullText += chunk;
            await onDelta(chunk);
        }

        return fullText;
    }

    public Task<bool> TestConnectionAsync(ChatOptions options, CancellationToken cancellationToken)
    {
        return Task.FromResult(true);
    }

    private static string GenerateEchoResponse(string userMessage)
    {
        return $"这是模拟回复。你说的是：「{userMessage}」\n\n" +
               $"这是一段较长的模拟文本，用于测试流式输出效果。" +
               $"每 {ChunkSizeDefault} 个字符发送一个增量块，" +
               $"块之间有短暂的延迟。这样可以验证 UI 的流式渲染是否正常工作。\n\n" +
               $"你可以随时点击停止按钮来中断生成过程。" +
               $"也可以点击重试按钮来重新生成回复。";
    }

    private const int ChunkSizeDefault = 5;
}
