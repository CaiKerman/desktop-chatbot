using DesktopChatbot.Core.Models;

namespace DesktopChatbot.Core.Abstractions;

/// <summary>
/// Event args for streaming chat response chunks.
/// </summary>
public class ChatStreamEventArgs : EventArgs
{
    public string RequestId { get; }
    public string Delta { get; }
    public bool IsComplete { get; }
    public string? ErrorMessage { get; }

    public ChatStreamEventArgs(string requestId, string delta, bool isComplete = false, string? errorMessage = null)
    {
        RequestId = requestId;
        Delta = delta;
        IsComplete = isComplete;
        ErrorMessage = errorMessage;
    }
}

/// <summary>
/// Chat service adapter interface. Implementations provide access to different LLM providers.
/// </summary>
public interface IChatService
{
    /// <summary>
    /// Name of the provider (e.g. "mock", "openai").
    /// </summary>
    string ProviderName { get; }

    /// <summary>
    /// Sends a chat request and streams the response.
    /// </summary>
    /// <param name="messages">Conversation history including the new user message.</param>
    /// <param name="options">Chat configuration options.</param>
    /// <param name="onDelta">Callback invoked for each text delta.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The full response text when complete.</returns>
    Task<string> SendChatAsync(
        IReadOnlyList<ChatMessage> messages,
        ChatOptions options,
        Func<string, Task> onDelta,
        CancellationToken cancellationToken);

    /// <summary>
    /// Tests the connection with the current options.
    /// </summary>
    Task<bool> TestConnectionAsync(ChatOptions options, CancellationToken cancellationToken);
}
