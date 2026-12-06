using Microsoft.Data.Sqlite;
using DesktopChatbot.Core.Abstractions;
using DesktopChatbot.Core.Models;

namespace DesktopChatbot.Storage.Sqlite;

/// <summary>
/// SQLite-based implementation of ISessionStorage.
/// Stores all session data in a local SQLite database file.
/// </summary>
public class SqliteSessionStorage : ISessionStorage
{
    private readonly string _dbPath;
    private readonly object _lock = new();

    public SqliteSessionStorage(string dbPath)
    {
        _dbPath = dbPath;
    }

    private SqliteConnection CreateConnection()
    {
        return new SqliteConnection($"Data Source={_dbPath}");
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(_dbPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS sessions (
    id TEXT PRIMARY KEY,
    title TEXT NOT NULL,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS messages (
    id TEXT PRIMARY KEY,
    session_id TEXT NOT NULL,
    role INTEGER NOT NULL,
    content TEXT NOT NULL,
    created_at TEXT NOT NULL,
    FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS idx_messages_session_id ON messages(session_id);
CREATE INDEX IF NOT EXISTS idx_messages_created_at ON messages(created_at);

CREATE TABLE IF NOT EXISTS reply_attempts (
    id TEXT PRIMARY KEY,
    session_id TEXT NOT NULL,
    user_message_id TEXT NOT NULL,
    status INTEGER NOT NULL,
    content TEXT NOT NULL,
    error_message TEXT,
    started_at TEXT NOT NULL,
    completed_at TEXT,
    attempt_number INTEGER NOT NULL,
    provider_name TEXT,
    FOREIGN KEY (session_id) REFERENCES sessions(id) ON DELETE CASCADE,
    FOREIGN KEY (user_message_id) REFERENCES messages(id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS idx_reply_attempts_session_id ON reply_attempts(session_id);
CREATE INDEX IF NOT EXISTS idx_reply_attempts_user_message ON reply_attempts(user_message_id);
";
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ChatSession>> ListSessionsAsync(CancellationToken cancellationToken = default)
    {
        var sessions = new List<ChatSession>();

        using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, title, created_at, updated_at FROM sessions ORDER BY updated_at DESC";

        using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            sessions.Add(new ChatSession
            {
                Id = reader.GetString(0),
                Title = reader.GetString(1),
                CreatedAt = DateTimeOffset.Parse(reader.GetString(2)),
                UpdatedAt = DateTimeOffset.Parse(reader.GetString(3))
            });
        }

        return sessions;
    }

    public async Task<ChatSession?> GetSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        // Get session metadata
        using var sessionCmd = conn.CreateCommand();
        sessionCmd.CommandText = "SELECT id, title, created_at, updated_at FROM sessions WHERE id = $id";
        sessionCmd.Parameters.AddWithValue("$id", sessionId);

        using var sessionReader = await sessionCmd.ExecuteReaderAsync(cancellationToken);
        if (!await sessionReader.ReadAsync(cancellationToken))
            return null;

        var session = new ChatSession
        {
            Id = sessionReader.GetString(0),
            Title = sessionReader.GetString(1),
            CreatedAt = DateTimeOffset.Parse(sessionReader.GetString(2)),
            UpdatedAt = DateTimeOffset.Parse(sessionReader.GetString(3))
        };

        // Load messages
        using var msgCmd = conn.CreateCommand();
        msgCmd.CommandText = "SELECT id, role, content, created_at FROM messages WHERE session_id = $sid ORDER BY created_at ASC";
        msgCmd.Parameters.AddWithValue("$sid", sessionId);

        using var msgReader = await msgCmd.ExecuteReaderAsync(cancellationToken);
        while (await msgReader.ReadAsync(cancellationToken))
        {
            session.Messages.Add(new ChatMessage
            {
                Id = msgReader.GetString(0),
                Role = (ChatRole)msgReader.GetInt32(1),
                Content = msgReader.GetString(2),
                CreatedAt = DateTimeOffset.Parse(msgReader.GetString(3))
            });
        }

        // Load reply attempts
        using var attemptCmd = conn.CreateCommand();
        attemptCmd.CommandText = @"
SELECT id, user_message_id, status, content, error_message, started_at, completed_at, attempt_number, provider_name
FROM reply_attempts WHERE session_id = $sid ORDER BY started_at ASC";
        attemptCmd.Parameters.AddWithValue("$sid", sessionId);

        using var attemptReader = await attemptCmd.ExecuteReaderAsync(cancellationToken);
        while (await attemptReader.ReadAsync(cancellationToken))
        {
            var attempt = new ReplyAttempt
            {
                Id = attemptReader.GetString(0),
                UserMessageId = attemptReader.GetString(1),
                SessionId = sessionId,
                Status = (ReplyStatus)attemptReader.GetInt32(2),
                Content = attemptReader.GetString(3),
                ErrorMessage = attemptReader.IsDBNull(4) ? null : attemptReader.GetString(4),
                StartedAt = DateTimeOffset.Parse(attemptReader.GetString(5)),
                CompletedAt = attemptReader.IsDBNull(6) ? null : DateTimeOffset.Parse(attemptReader.GetString(6)),
                AttemptNumber = attemptReader.GetInt32(7),
                ProviderName = attemptReader.IsDBNull(8) ? null : attemptReader.GetString(8)
            };
            session.ReplyAttempts.Add(attempt);
        }

        return session;
    }

    public async Task CreateSessionAsync(ChatSession session, CancellationToken cancellationToken = default)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT INTO sessions (id, title, created_at, updated_at) VALUES ($id, $title, $created, $updated)";
        cmd.Parameters.AddWithValue("$id", session.Id);
        cmd.Parameters.AddWithValue("$title", session.Title);
        cmd.Parameters.AddWithValue("$created", session.CreatedAt.ToString("o"));
        cmd.Parameters.AddWithValue("$updated", session.UpdatedAt.ToString("o"));

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateSessionAsync(ChatSession session, CancellationToken cancellationToken = default)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE sessions SET title = $title, updated_at = $updated WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", session.Id);
        cmd.Parameters.AddWithValue("$title", session.Title);
        cmd.Parameters.AddWithValue("$updated", session.UpdatedAt.ToString("o"));

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM sessions WHERE id = $id";
        cmd.Parameters.AddWithValue("$id", sessionId);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task AddMessageAsync(string sessionId, ChatMessage message, CancellationToken cancellationToken = default)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
INSERT INTO messages (id, session_id, role, content, created_at)
VALUES ($id, $sid, $role, $content, $created)";
        cmd.Parameters.AddWithValue("$id", message.Id);
        cmd.Parameters.AddWithValue("$sid", sessionId);
        cmd.Parameters.AddWithValue("$role", (int)message.Role);
        cmd.Parameters.AddWithValue("$content", message.Content);
        cmd.Parameters.AddWithValue("$created", message.CreatedAt.ToString("o"));

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateMessageAsync(string sessionId, ChatMessage message, CancellationToken cancellationToken = default)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE messages SET content = $content WHERE id = $id AND session_id = $sid";
        cmd.Parameters.AddWithValue("$id", message.Id);
        cmd.Parameters.AddWithValue("$sid", sessionId);
        cmd.Parameters.AddWithValue("$content", message.Content);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task AddReplyAttemptAsync(string sessionId, ReplyAttempt attempt, CancellationToken cancellationToken = default)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
INSERT INTO reply_attempts (id, session_id, user_message_id, status, content, error_message, started_at, completed_at, attempt_number, provider_name)
VALUES ($id, $sid, $umid, $status, $content, $err, $started, $completed, $anum, $provider)";
        cmd.Parameters.AddWithValue("$id", attempt.Id);
        cmd.Parameters.AddWithValue("$sid", sessionId);
        cmd.Parameters.AddWithValue("$umid", attempt.UserMessageId);
        cmd.Parameters.AddWithValue("$status", (int)attempt.Status);
        cmd.Parameters.AddWithValue("$content", attempt.Content);
        cmd.Parameters.AddWithValue("$err", attempt.ErrorMessage ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$started", attempt.StartedAt.ToString("o"));
        cmd.Parameters.AddWithValue("$completed", attempt.CompletedAt.HasValue ? attempt.CompletedAt.Value.ToString("o") : (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$anum", attempt.AttemptNumber);
        cmd.Parameters.AddWithValue("$provider", attempt.ProviderName ?? (object)DBNull.Value);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateReplyAttemptAsync(string sessionId, ReplyAttempt attempt, CancellationToken cancellationToken = default)
    {
        using var conn = CreateConnection();
        await conn.OpenAsync(cancellationToken);

        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
UPDATE reply_attempts SET
    status = $status,
    content = $content,
    error_message = $err,
    completed_at = $completed
WHERE id = $id AND session_id = $sid";
        cmd.Parameters.AddWithValue("$id", attempt.Id);
        cmd.Parameters.AddWithValue("$sid", sessionId);
        cmd.Parameters.AddWithValue("$status", (int)attempt.Status);
        cmd.Parameters.AddWithValue("$content", attempt.Content);
        cmd.Parameters.AddWithValue("$err", attempt.ErrorMessage ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$completed", attempt.CompletedAt.HasValue ? attempt.CompletedAt.Value.ToString("o") : (object)DBNull.Value);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}
