using DesktopChatbot.Core.Models;

namespace DesktopChatbot.Core.Abstractions;

/// <summary>
/// Storage interface for persisting chat sessions, messages, and reply attempts.
/// </summary>
public interface ISessionStorage
{
    /// <summary>
    /// Initializes the storage (creates tables, etc.).
    /// </summary>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists all sessions ordered by updated time descending.
    /// </summary>
    Task<IReadOnlyList<ChatSession>> ListSessionsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets a full session with all messages and reply attempts.
    /// </summary>
    Task<ChatSession?> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new session.
    /// </summary>
    Task CreateSessionAsync(ChatSession session, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates session metadata (title, updated time).
    /// </summary>
    Task UpdateSessionAsync(ChatSession session, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes a session and all its data.
    /// </summary>
    Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a message to a session.
    /// </summary>
    Task AddMessageAsync(string sessionId, ChatMessage message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates message content.
    /// </summary>
    Task UpdateMessageAsync(string sessionId, ChatMessage message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a reply attempt.
    /// </summary>
    Task AddReplyAttemptAsync(string sessionId, ReplyAttempt attempt, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates a reply attempt status and content.
    /// </summary>
    Task UpdateReplyAttemptAsync(string sessionId, ReplyAttempt attempt, CancellationToken cancellationToken = default);
}
