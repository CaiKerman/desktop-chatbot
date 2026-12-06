namespace DesktopChatbot.Core.Models;

/// <summary>
/// Represents one attempt to generate an assistant reply for a user message.
/// A single user message may have multiple reply attempts (e.g. retry after failure/stop).
/// </summary>
public class ReplyAttempt
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string UserMessageId { get; set; } = string.Empty;
    public string SessionId { get; set; } = string.Empty;
    public ReplyStatus Status { get; set; } = ReplyStatus.Generating;
    public string Content { get; set; } = string.Empty;
    public string? ErrorMessage { get; set; }
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? CompletedAt { get; set; }
    public int AttemptNumber { get; set; } = 1;
    public string? ProviderName { get; set; }
}
