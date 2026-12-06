namespace DesktopChatbot.Core.Models;

public class ChatSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "新对话";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public List<ChatMessage> Messages { get; set; } = new();
    public List<ReplyAttempt> ReplyAttempts { get; set; } = new();

    /// <summary>
    /// Returns the latest reply attempt for the most recent user message,
    /// or null if there is no pending/active reply.
    /// </summary>
    public ReplyAttempt? GetActiveReplyAttempt()
    {
        var latestUserMessage = Messages.LastOrDefault(m => m.Role == ChatRole.User);
        if (latestUserMessage == null) return null;

        return ReplyAttempts
            .Where(r => r.UserMessageId == latestUserMessage.Id)
            .OrderByDescending(r => r.AttemptNumber)
            .FirstOrDefault();
    }

    public void UpdateTitleFromFirstMessage()
    {
        var firstUserMessage = Messages.FirstOrDefault(m => m.Role == ChatRole.User);
        if (firstUserMessage != null && !string.IsNullOrWhiteSpace(firstUserMessage.Content))
        {
            var content = firstUserMessage.Content.Trim();
            Title = content.Length > 30 ? content.Substring(0, 30) + "..." : content;
        }
    }
}
