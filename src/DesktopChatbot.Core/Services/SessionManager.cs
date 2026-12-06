using DesktopChatbot.Core.Abstractions;
using DesktopChatbot.Core.Models;

namespace DesktopChatbot.Core.Services;

/// <summary>
/// Orchestrates chat sessions: sending messages, managing reply attempts,
/// handling cancellation/retry, and coordinating with storage and chat service.
/// </summary>
public class SessionManager
{
    private readonly IChatService _chatService;
    private readonly ISessionStorage _storage;
    private readonly Dictionary<string, ChatSession> _sessions = new();
    private readonly Dictionary<string, CancellationTokenSource> _activeRequests = new();
    private readonly object _lock = new();

    public ChatOptions DefaultOptions { get; set; } = new();

    /// <summary>
    /// Raised when a session is added or its metadata changes.
    /// </summary>
    public event EventHandler<string>? SessionListChanged;

    /// <summary>
    /// Raised when a message is added to a session.
    /// </summary>
    public event EventHandler<(string SessionId, ChatMessage Message)>? MessageAdded;

    /// <summary>
    /// Raised when a reply attempt is updated (e.g. streaming delta, status change).
    /// </summary>
    public event EventHandler<(string SessionId, ReplyAttempt Attempt)>? ReplyAttemptUpdated;

    /// <summary>
    /// Raised when a reply attempt is added.
    /// </summary>
    public event EventHandler<(string SessionId, ReplyAttempt Attempt)>? ReplyAttemptAdded;

    public SessionManager(IChatService chatService, ISessionStorage storage)
    {
        _chatService = chatService;
        _storage = storage;
    }

    /// <summary>
    /// Initializes the storage and loads session list.
    /// </summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _storage.InitializeAsync(cancellationToken);
        var sessions = await _storage.ListSessionsAsync(cancellationToken);
        lock (_lock)
        {
            foreach (var s in sessions)
            {
                _sessions[s.Id] = s;
            }
        }
    }

    /// <summary>
    /// Gets all sessions ordered by updated time descending.
    /// </summary>
    public IReadOnlyList<ChatSession> GetSessions()
    {
        lock (_lock)
        {
            return _sessions.Values
                .OrderByDescending(s => s.UpdatedAt)
                .ToList();
        }
    }

    /// <summary>
    /// Gets a full session with messages and reply attempts, loading from storage if not cached.
    /// </summary>
    public async Task<ChatSession?> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ChatSession? session;
        lock (_lock)
        {
            _sessions.TryGetValue(sessionId, out session);
        }

        if (session != null && session.Messages.Count > 0)
            return session;

        var loaded = await _storage.GetSessionAsync(sessionId, cancellationToken);
        if (loaded != null)
        {
            lock (_lock)
            {
                _sessions[loaded.Id] = loaded;
            }
        }
        return loaded;
    }

    /// <summary>
    /// Creates a new session.
    /// </summary>
    public async Task<ChatSession> CreateSessionAsync(CancellationToken cancellationToken = default)
    {
        var session = new ChatSession();
        await _storage.CreateSessionAsync(session, cancellationToken);
        lock (_lock)
        {
            _sessions[session.Id] = session;
        }
        SessionListChanged?.Invoke(this, session.Id);
        return session;
    }

    /// <summary>
    /// Deletes a session.
    /// </summary>
    public async Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        // Stop any active request first
        StopReply(sessionId);

        await _storage.DeleteSessionAsync(sessionId, cancellationToken);
        lock (_lock)
        {
            _sessions.Remove(sessionId);
            _activeRequests.Remove(sessionId);
        }
        SessionListChanged?.Invoke(this, sessionId);
    }

    /// <summary>
    /// Sends a user message and starts generating a reply.
    /// </summary>
    public async Task<ReplyAttempt> SendMessageAsync(string sessionId, string userText, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userText))
            throw new ArgumentException("Message text cannot be empty.", nameof(userText));

        var session = await GetSessionAsync(sessionId, cancellationToken)
            ?? throw new InvalidOperationException($"Session {sessionId} not found.");

        // Stop any active reply in this session first
        StopReply(sessionId);

        var userMessage = new ChatMessage
        {
            Role = ChatRole.User,
            Content = userText.Trim()
        };

        // Add user message
        session.Messages.Add(userMessage);
        session.UpdatedAt = DateTimeOffset.Now;
        if (session.Messages.Count(m => m.Role == ChatRole.User) == 1)
        {
            session.UpdateTitleFromFirstMessage();
        }

        await _storage.AddMessageAsync(sessionId, userMessage, cancellationToken);
        await _storage.UpdateSessionAsync(session, cancellationToken);
        MessageAdded?.Invoke(this, (sessionId, userMessage));

        // Create reply attempt
        var attempt = new ReplyAttempt
        {
            UserMessageId = userMessage.Id,
            SessionId = sessionId,
            Status = ReplyStatus.Generating,
            ProviderName = DefaultOptions.ProviderName,
            AttemptNumber = GetNextAttemptNumber(session, userMessage.Id)
        };

        session.ReplyAttempts.Add(attempt);
        await _storage.AddReplyAttemptAsync(sessionId, attempt, cancellationToken);
        ReplyAttemptAdded?.Invoke(this, (sessionId, attempt));

        // Start generation in background
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_lock)
        {
            _activeRequests[sessionId] = cts;
        }

        _ = Task.Run(() => GenerateReplyAsync(sessionId, attempt, cts.Token), cts.Token);

        return attempt;
    }

    /// <summary>
    /// Retries the last user message (creates a new reply attempt).
    /// </summary>
    public async Task<ReplyAttempt?> RetryLastMessageAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var session = await GetSessionAsync(sessionId, cancellationToken)
            ?? throw new InvalidOperationException($"Session {sessionId} not found.");

        var lastUserMessage = session.Messages.LastOrDefault(m => m.Role == ChatRole.User);
        if (lastUserMessage == null)
            return null;

        // Stop any active reply
        StopReply(sessionId);

        var attempt = new ReplyAttempt
        {
            UserMessageId = lastUserMessage.Id,
            SessionId = sessionId,
            Status = ReplyStatus.Generating,
            ProviderName = DefaultOptions.ProviderName,
            AttemptNumber = GetNextAttemptNumber(session, lastUserMessage.Id)
        };

        session.ReplyAttempts.Add(attempt);
        session.UpdatedAt = DateTimeOffset.Now;
        await _storage.AddReplyAttemptAsync(sessionId, attempt, cancellationToken);
        await _storage.UpdateSessionAsync(session, cancellationToken);
        ReplyAttemptAdded?.Invoke(this, (sessionId, attempt));

        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        lock (_lock)
        {
            _activeRequests[sessionId] = cts;
        }

        _ = Task.Run(() => GenerateReplyAsync(sessionId, attempt, cts.Token), cts.Token);

        return attempt;
    }

    /// <summary>
    /// Stops the currently active reply in a session.
    /// </summary>
    public void StopReply(string sessionId)
    {
        CancellationTokenSource? cts;
        lock (_lock)
        {
            if (_activeRequests.TryGetValue(sessionId, out cts))
            {
                _activeRequests.Remove(sessionId);
            }
        }

        if (cts != null && !cts.IsCancellationRequested)
        {
            try { cts.Cancel(); } catch { }
        }
    }

    /// <summary>
    /// Checks if a session has an active reply being generated.
    /// </summary>
    public bool IsGenerating(string sessionId)
    {
        lock (_lock)
        {
            return _activeRequests.ContainsKey(sessionId);
        }
    }

    private async Task GenerateReplyAsync(string sessionId, ReplyAttempt attempt, CancellationToken cancellationToken)
    {
        ChatSession? session;
        lock (_lock)
        {
            _sessions.TryGetValue(sessionId, out session);
        }

        if (session == null) return;

        // Build context: all messages up to and including the user message for this attempt
        var userMessageIndex = session.Messages.FindIndex(m => m.Id == attempt.UserMessageId);
        if (userMessageIndex < 0) return;

        var contextMessages = session.Messages
            .Take(userMessageIndex + 1)
            .ToList();

        // Also include completed assistant messages before the user message
        // (already included via Take)

        var requestId = attempt.Id;
        var fullText = string.Empty;

        try
        {
            fullText = await _chatService.SendChatAsync(
                contextMessages,
                DefaultOptions,
                async delta =>
                {
                    // Check cancellation inside delta callback
                    cancellationToken.ThrowIfCancellationRequested();

                    // Verify this attempt is still the active one for this session
                    // (prevents late events from a cancelled request from polluting state)
                    lock (_lock)
                    {
                        if (!_activeRequests.ContainsKey(sessionId))
                            return; // request was stopped, ignore late delta
                    }

                    fullText += delta;
                    attempt.Content = fullText;
                    ReplyAttemptUpdated?.Invoke(this, (sessionId, attempt));
                    await _storage.UpdateReplyAttemptAsync(sessionId, attempt, cancellationToken);
                },
                cancellationToken);

            // Final state
            cancellationToken.ThrowIfCancellationRequested();

            lock (_lock)
            {
                if (!_activeRequests.ContainsKey(sessionId))
                    return; // stopped during finalization
            }

            attempt.Content = fullText;
            attempt.Status = ReplyStatus.Completed;
            attempt.CompletedAt = DateTimeOffset.Now;

            // Add assistant message
            var assistantMessage = new ChatMessage
            {
                Role = ChatRole.Assistant,
                Content = fullText
            };
            session.Messages.Add(assistantMessage);
            session.UpdatedAt = DateTimeOffset.Now;

            await _storage.UpdateReplyAttemptAsync(sessionId, attempt, cancellationToken);
            await _storage.AddMessageAsync(sessionId, assistantMessage, cancellationToken);
            await _storage.UpdateSessionAsync(session, cancellationToken);

            ReplyAttemptUpdated?.Invoke(this, (sessionId, attempt));
            MessageAdded?.Invoke(this, (sessionId, assistantMessage));
        }
        catch (OperationCanceledException)
        {
            attempt.Status = ReplyStatus.Stopped;
            attempt.CompletedAt = DateTimeOffset.Now;
            attempt.Content = fullText;

            await _storage.UpdateReplyAttemptAsync(sessionId, attempt, default);
            ReplyAttemptUpdated?.Invoke(this, (sessionId, attempt));
        }
        catch (Exception ex)
        {
            attempt.Status = ReplyStatus.Failed;
            attempt.ErrorMessage = ex.Message;
            attempt.CompletedAt = DateTimeOffset.Now;
            attempt.Content = fullText;

            await _storage.UpdateReplyAttemptAsync(sessionId, attempt, default);
            ReplyAttemptUpdated?.Invoke(this, (sessionId, attempt));
        }
        finally
        {
            lock (_lock)
            {
                // Only remove if this request's CTS is still the active one.
                // This prevents a late-finishing old request from removing
                // a newer request's CTS entry.
                if (_activeRequests.TryGetValue(sessionId, out var activeCts) &&
                    activeCts.Token == cancellationToken)
                {
                    _activeRequests.Remove(sessionId);
                }
            }
        }
    }

    private static int GetNextAttemptNumber(ChatSession session, string userMessageId)
    {
        var existing = session.ReplyAttempts
            .Where(r => r.UserMessageId == userMessageId)
            .Max(r => (int?)r.AttemptNumber) ?? 0;
        return existing + 1;
    }
}
