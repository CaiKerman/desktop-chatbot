using DesktopChatbot.Core.Models;
using DesktopChatbot.Storage.Sqlite;

namespace DesktopChatbot.Tests;

public class SqliteStorageTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteSessionStorage _storage;

    public SqliteStorageTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"storage_test_{Guid.NewGuid():N}.db");
        _storage = new SqliteSessionStorage(_dbPath);
        _storage.InitializeAsync().Wait();
    }

    public void Dispose()
    {
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }

    [Fact]
    public async Task CreateAndGetSession_RoundTripsCorrectly()
    {
        // Arrange
        var session = new ChatSession
        {
            Id = "test-session-1",
            Title = "Test Session",
            CreatedAt = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero)
        };

        // Act
        await _storage.CreateSessionAsync(session);
        var loaded = await _storage.GetSessionAsync("test-session-1");

        // Assert
        Assert.NotNull(loaded);
        Assert.Equal("test-session-1", loaded.Id);
        Assert.Equal("Test Session", loaded.Title);
    }

    [Fact]
    public async Task ListSessions_ReturnsOrderedByUpdatedAt()
    {
        // Arrange
        var session1 = new ChatSession
        {
            Id = "old-session",
            Title = "Old",
            UpdatedAt = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero)
        };
        var session2 = new ChatSession
        {
            Id = "new-session",
            Title = "New",
            UpdatedAt = new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero)
        };

        await _storage.CreateSessionAsync(session1);
        await _storage.CreateSessionAsync(session2);

        // Act
        var sessions = await _storage.ListSessionsAsync();

        // Assert - newest first
        Assert.Equal(2, sessions.Count);
        Assert.Equal("new-session", sessions[0].Id);
        Assert.Equal("old-session", sessions[1].Id);
    }

    [Fact]
    public async Task AddAndLoadMessages_PreservesOrder()
    {
        // Arrange
        var session = new ChatSession { Id = "msg-test" };
        await _storage.CreateSessionAsync(session);

        var msg1 = new ChatMessage
        {
            Id = "msg1",
            Role = ChatRole.User,
            Content = "Hello",
            CreatedAt = new DateTimeOffset(2024, 1, 1, 0, 0, 1, TimeSpan.Zero)
        };
        var msg2 = new ChatMessage
        {
            Id = "msg2",
            Role = ChatRole.Assistant,
            Content = "Hi there",
            CreatedAt = new DateTimeOffset(2024, 1, 1, 0, 0, 2, TimeSpan.Zero)
        };

        // Act
        await _storage.AddMessageAsync("msg-test", msg1);
        await _storage.AddMessageAsync("msg-test", msg2);
        var loaded = await _storage.GetSessionAsync("msg-test");

        // Assert
        Assert.NotNull(loaded);
        Assert.Equal(2, loaded.Messages.Count);
        Assert.Equal("Hello", loaded.Messages[0].Content);
        Assert.Equal(ChatRole.User, loaded.Messages[0].Role);
        Assert.Equal("Hi there", loaded.Messages[1].Content);
        Assert.Equal(ChatRole.Assistant, loaded.Messages[1].Role);
    }

    [Fact]
    public async Task ReplyAttempts_SaveAndLoadCorrectly()
    {
        // Arrange
        var session = new ChatSession { Id = "attempt-test" };
        await _storage.CreateSessionAsync(session);

        var userMsg = new ChatMessage
        {
            Id = "user-msg-1",
            Role = ChatRole.User,
            Content = "Test"
        };
        await _storage.AddMessageAsync("attempt-test", userMsg);

        var attempt1 = new ReplyAttempt
        {
            Id = "attempt-1",
            UserMessageId = "user-msg-1",
            SessionId = "attempt-test",
            Status = ReplyStatus.Failed,
            Content = "Partial",
            ErrorMessage = "Network error",
            AttemptNumber = 1,
            ProviderName = "mock"
        };
        var attempt2 = new ReplyAttempt
        {
            Id = "attempt-2",
            UserMessageId = "user-msg-1",
            SessionId = "attempt-test",
            Status = ReplyStatus.Completed,
            Content = "Full response",
            AttemptNumber = 2,
            ProviderName = "mock",
            CompletedAt = DateTimeOffset.Now
        };

        // Act
        await _storage.AddReplyAttemptAsync("attempt-test", attempt1);
        await _storage.AddReplyAttemptAsync("attempt-test", attempt2);

        // Update attempt1 to test update
        attempt1.Content = "Updated partial";
        await _storage.UpdateReplyAttemptAsync("attempt-test", attempt1);

        var loaded = await _storage.GetSessionAsync("attempt-test");

        // Assert
        Assert.NotNull(loaded);
        Assert.Equal(2, loaded.ReplyAttempts.Count);

        var loadedAttempt1 = loaded.ReplyAttempts.First(a => a.Id == "attempt-1");
        Assert.Equal(ReplyStatus.Failed, loadedAttempt1.Status);
        Assert.Equal("Updated partial", loadedAttempt1.Content);
        Assert.Equal("Network error", loadedAttempt1.ErrorMessage);
        Assert.Equal(1, loadedAttempt1.AttemptNumber);

        var loadedAttempt2 = loaded.ReplyAttempts.First(a => a.Id == "attempt-2");
        Assert.Equal(ReplyStatus.Completed, loadedAttempt2.Status);
        Assert.Equal("Full response", loadedAttempt2.Content);
        Assert.Equal(2, loadedAttempt2.AttemptNumber);
        Assert.NotNull(loadedAttempt2.CompletedAt);
    }

    [Fact]
    public async Task DeleteSession_CascadesToMessagesAndAttempts()
    {
        // Arrange
        var session = new ChatSession { Id = "delete-test" };
        await _storage.CreateSessionAsync(session);
        await _storage.AddMessageAsync("delete-test", new ChatMessage { Id = "m1", Role = ChatRole.User, Content = "Hi" });
        await _storage.AddReplyAttemptAsync("delete-test", new ReplyAttempt
        {
            Id = "a1",
            UserMessageId = "m1",
            SessionId = "delete-test",
            Status = ReplyStatus.Completed,
            Content = "Hello"
        });

        // Act
        await _storage.DeleteSessionAsync("delete-test");
        var loaded = await _storage.GetSessionAsync("delete-test");

        // Assert
        Assert.Null(loaded);
    }

    [Fact]
    public async Task UpdateSession_UpdatesTitleAndTimestamp()
    {
        // Arrange
        var session = new ChatSession { Id = "update-test", Title = "Old Title" };
        await _storage.CreateSessionAsync(session);

        // Act
        session.Title = "New Title";
        session.UpdatedAt = new DateTimeOffset(2025, 6, 15, 0, 0, 0, TimeSpan.Zero);
        await _storage.UpdateSessionAsync(session);

        var loaded = await _storage.GetSessionAsync("update-test");

        // Assert
        Assert.NotNull(loaded);
        Assert.Equal("New Title", loaded.Title);
        Assert.Equal(new DateTimeOffset(2025, 6, 15, 0, 0, 0, TimeSpan.Zero), loaded.UpdatedAt);
    }

    [Fact]
    public async Task GetSession_NonExistent_ReturnsNull()
    {
        // Act
        var result = await _storage.GetSessionAsync("nonexistent-id");

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public async Task Initialize_Idempotent()
    {
        // Act - call initialize multiple times
        await _storage.InitializeAsync();
        await _storage.InitializeAsync();
        await _storage.InitializeAsync();

        // Assert - should not throw, and operations still work
        var session = new ChatSession { Id = "idempotent-test" };
        await _storage.CreateSessionAsync(session);
        var loaded = await _storage.GetSessionAsync("idempotent-test");
        Assert.NotNull(loaded);
    }
}
