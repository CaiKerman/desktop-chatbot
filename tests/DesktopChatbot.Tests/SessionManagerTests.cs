using DesktopChatbot.Adapters.Mock;
using DesktopChatbot.Core.Models;
using DesktopChatbot.Core.Services;
using DesktopChatbot.Storage.Sqlite;

namespace DesktopChatbot.Tests;

public class SessionManagerTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteSessionStorage _storage;
    private readonly MockChatService _mockService;
    private readonly SessionManager _sessionManager;

    public SessionManagerTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"chatbot_test_{Guid.NewGuid():N}.db");
        _storage = new SqliteSessionStorage(_dbPath);
        _mockService = new MockChatService
        {
            ChunkDelayMs = 10,
            ChunkSize = 3,
            FixedResponse = "Hello world, this is a test response."
        };
        _sessionManager = new SessionManager(_mockService, _storage);
        _sessionManager.DefaultOptions = new ChatOptions { ProviderName = "mock" };
        _sessionManager.InitializeAsync().Wait();
    }

    public void Dispose()
    {
        if (File.Exists(_dbPath))
        {
            try { File.Delete(_dbPath); } catch { }
        }
    }

    [Fact]
    public async Task CreateSession_ReturnsSessionWithDefaultTitle()
    {
        // Act
        var session = await _sessionManager.CreateSessionAsync();

        // Assert
        Assert.NotNull(session);
        Assert.NotEmpty(session.Id);
        Assert.Equal("新对话", session.Title);
        Assert.Empty(session.Messages);
    }

    [Fact]
    public async Task SendMessage_AddsUserMessageAndStartsReply()
    {
        // Arrange
        var session = await _sessionManager.CreateSessionAsync();
        var replyAttemptTcs = new TaskCompletionSource<ReplyAttempt>();

        _sessionManager.ReplyAttemptAdded += (s, e) =>
        {
            if (e.SessionId == session.Id)
                replyAttemptTcs.TrySetResult(e.Attempt);
        };

        // Act
        var attempt = await _sessionManager.SendMessageAsync(session.Id, "Hello");

        // Assert
        Assert.NotNull(attempt);
        Assert.Equal(ReplyStatus.Generating, attempt.Status);
        Assert.Equal(session.Id, attempt.SessionId);

        // Wait for reply attempt added event
        var addedAttempt = await replyAttemptTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(ReplyStatus.Generating, addedAttempt.Status);
    }

    [Fact]
    public async Task SendMessage_CompletesWithFullResponse()
    {
        // Arrange
        var session = await _sessionManager.CreateSessionAsync();
        var completionTcs = new TaskCompletionSource<string>();

        _sessionManager.MessageAdded += (s, e) =>
        {
            if (e.SessionId == session.Id && e.Message.Role == ChatRole.Assistant)
                completionTcs.TrySetResult(e.Message.Content);
        };

        // Act
        await _sessionManager.SendMessageAsync(session.Id, "Hello");
        var response = await completionTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal("Hello world, this is a test response.", response);

        var loadedSession = await _sessionManager.GetSessionAsync(session.Id);
        Assert.NotNull(loadedSession);
        Assert.Equal(2, loadedSession.Messages.Count); // user + assistant
        Assert.Equal(ChatRole.User, loadedSession.Messages[0].Role);
        Assert.Equal(ChatRole.Assistant, loadedSession.Messages[1].Role);
    }

    [Fact]
    public async Task SendMessage_StreamsIncrementalContent()
    {
        // Arrange
        var session = await _sessionManager.CreateSessionAsync();
        var deltaCount = 0;
        var completionTcs = new TaskCompletionSource<bool>();

        _sessionManager.ReplyAttemptUpdated += (s, e) =>
        {
            if (e.SessionId == session.Id)
            {
                deltaCount++;
                if (e.Attempt.Status == ReplyStatus.Completed)
                    completionTcs.TrySetResult(true);
            }
        };

        // Act
        await _sessionManager.SendMessageAsync(session.Id, "Hi");
        await completionTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert - should have multiple updates (streaming chunks)
        Assert.True(deltaCount > 1, $"Expected multiple delta updates, got {deltaCount}");
    }

    [Fact]
    public async Task StopReply_MarksReplyAsStopped()
    {
        // Arrange
        _mockService.ChunkDelayMs = 200; // slow down for reliable stop
        _mockService.FixedResponse = new string('a', 100);
        var session = await _sessionManager.CreateSessionAsync();
        var stoppedTcs = new TaskCompletionSource<ReplyStatus>();

        _sessionManager.ReplyAttemptUpdated += (s, e) =>
        {
            if (e.SessionId == session.Id && e.Attempt.Status != ReplyStatus.Generating)
                stoppedTcs.TrySetResult(e.Attempt.Status);
        };

        // Act
        await _sessionManager.SendMessageAsync(session.Id, "Hello");
        await Task.Delay(100); // let it start generating
        _sessionManager.StopReply(session.Id);

        var finalStatus = await stoppedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Assert
        Assert.Equal(ReplyStatus.Stopped, finalStatus);
        Assert.True(_sessionManager.GetSessionAsync(session.Id).Result!.ReplyAttempts
            .Any(r => r.Status == ReplyStatus.Stopped));
    }

    [Fact]
    public async Task RetryAfterStop_CreatesNewAttempt()
    {
        // Arrange
        _mockService.ChunkDelayMs = 10;
        _mockService.FixedResponse = "Retry successful";
        var session = await _sessionManager.CreateSessionAsync();

        // First send + stop
        var stoppedTcs = new TaskCompletionSource<bool>();
        _sessionManager.ReplyAttemptUpdated += (s, e) =>
        {
            if (e.SessionId == session.Id && e.Attempt.Status == ReplyStatus.Stopped)
                stoppedTcs.TrySetResult(true);
        };

        _mockService.ChunkDelayMs = 500;
        await _sessionManager.SendMessageAsync(session.Id, "First message");
        await Task.Delay(50);
        _sessionManager.StopReply(session.Id);
        await stoppedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Reset mock for retry
        _mockService.ChunkDelayMs = 10;
        var attempt1Count = _sessionManager.GetSessionAsync(session.Id).Result!
            .ReplyAttempts.Count(r => r.UserMessageId == _sessionManager.GetSessionAsync(session.Id).Result!.Messages.Last(m => m.Role == ChatRole.User).Id);

        // Act - retry
        var completionTcs = new TaskCompletionSource<bool>();
        _sessionManager.MessageAdded += (s, e) =>
        {
            if (e.SessionId == session.Id && e.Message.Role == ChatRole.Assistant)
                completionTcs.TrySetResult(true);
        };

        var retryAttempt = await _sessionManager.RetryLastMessageAsync(session.Id);

        // Assert
        Assert.NotNull(retryAttempt);
        Assert.Equal(2, retryAttempt.AttemptNumber);

        await completionTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var loadedSession = await _sessionManager.GetSessionAsync(session.Id);
        var userMsgId = loadedSession!.Messages.Last(m => m.Role == ChatRole.User).Id;
        var attempts = loadedSession.ReplyAttempts.Where(r => r.UserMessageId == userMsgId).ToList();

        Assert.Equal(2, attempts.Count);
        Assert.Equal(ReplyStatus.Stopped, attempts[0].Status);
        Assert.Equal(ReplyStatus.Completed, attempts[1].Status);
    }

    [Fact]
    public async Task MultiTurnConversation_UsesContext()
    {
        // Arrange
        var session = await _sessionManager.CreateSessionAsync();
        var responses = new List<string>();
        var responseCount = 0;
        var tcs = new TaskCompletionSource<bool>();

        _sessionManager.MessageAdded += (s, e) =>
        {
            if (e.SessionId == session.Id && e.Message.Role == ChatRole.Assistant)
            {
                responses.Add(e.Message.Content);
                responseCount++;
                if (responseCount >= 2)
                    tcs.TrySetResult(true);
            }
        };

        // Act - send two messages
        await _sessionManager.SendMessageAsync(session.Id, "First message");
        await Task.Delay(500); // wait for first to complete
        await _sessionManager.SendMessageAsync(session.Id, "Second message");
        await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal(2, responses.Count);
        var loadedSession = await _sessionManager.GetSessionAsync(session.Id);
        Assert.Equal(4, loadedSession!.Messages.Count); // 2 user + 2 assistant
    }

    [Fact]
    public async Task StopThenStartNewRound_NewRoundIsCleanAndUnpolluted()
    {
        // Arrange
        _mockService.ChunkDelayMs = 10;
        _mockService.FixedResponse = "First response";
        var session = await _sessionManager.CreateSessionAsync();

        // First round: start then immediately stop
        var firstStoppedTcs = new TaskCompletionSource<bool>();
        _sessionManager.ReplyAttemptUpdated += (s, e) =>
        {
            if (e.SessionId == session.Id && e.Attempt.Status == ReplyStatus.Stopped)
                firstStoppedTcs.TrySetResult(true);
        };

        _mockService.ChunkDelayMs = 200; // slow enough to stop mid-stream
        _mockService.FixedResponse = new string('a', 200);
        await _sessionManager.SendMessageAsync(session.Id, "First message");
        await Task.Delay(50); // let it start
        _sessionManager.StopReply(session.Id);
        await firstStoppedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Verify stopped state
        var stoppedSession = await _sessionManager.GetSessionAsync(session.Id);
        Assert.Single(stoppedSession!.Messages.Where(m => m.Role == ChatRole.User));
        Assert.Empty(stoppedSession.Messages.Where(m => m.Role == ChatRole.Assistant));
        var stoppedAttempt = stoppedSession.ReplyAttempts.Last();
        Assert.Equal(ReplyStatus.Stopped, stoppedAttempt.Status);

        // Second round: clean new request
        _mockService.ChunkDelayMs = 10;
        _mockService.FixedResponse = "Clean second response";

        var secondCompletedTcs = new TaskCompletionSource<bool>();
        _sessionManager.MessageAdded += (s, e) =>
        {
            if (e.SessionId == session.Id && e.Message.Role == ChatRole.Assistant
                && e.Message.Content == "Clean second response")
            {
                secondCompletedTcs.TrySetResult(true);
            }
        };

        await _sessionManager.SendMessageAsync(session.Id, "Second message");
        await secondCompletedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert: second round completed cleanly
        var finalSession = await _sessionManager.GetSessionAsync(session.Id);
        var userMessages = finalSession!.Messages.Where(m => m.Role == ChatRole.User).ToList();
        var assistantMessages = finalSession.Messages.Where(m => m.Role == ChatRole.Assistant).ToList();

        Assert.Equal(2, userMessages.Count);
        Assert.Single(assistantMessages); // only the completed second response
        Assert.Equal("Clean second response", assistantMessages[0].Content);

        // Verify two reply attempts exist for the first user message (stopped + retry = not applicable here)
        // Actually: first user msg has 1 stopped attempt, second user msg has 1 completed attempt
        Assert.Equal(2, finalSession.ReplyAttempts.Count);
        Assert.Equal(ReplyStatus.Stopped, finalSession.ReplyAttempts[0].Status);
        Assert.Equal(ReplyStatus.Completed, finalSession.ReplyAttempts[1].Status);
    }

    [Fact]
    public async Task ErrorDuringGeneration_MarksReplyAsFailed()
    {
        // Arrange
        _mockService.SimulatedError = new InvalidOperationException("Test error");
        _mockService.ErrorAtProgress = 0.3;
        _mockService.ChunkDelayMs = 10;
        _mockService.FixedResponse = "This will fail halfway";

        var session = await _sessionManager.CreateSessionAsync();
        var failedTcs = new TaskCompletionSource<ReplyAttempt>();

        _sessionManager.ReplyAttemptUpdated += (s, e) =>
        {
            if (e.SessionId == session.Id && e.Attempt.Status == ReplyStatus.Failed)
                failedTcs.TrySetResult(e.Attempt);
        };

        // Act
        await _sessionManager.SendMessageAsync(session.Id, "Hello");
        var failedAttempt = await failedTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        Assert.Equal(ReplyStatus.Failed, failedAttempt.Status);
        Assert.Equal("Test error", failedAttempt.ErrorMessage);
        Assert.NotEmpty(failedAttempt.Content); // partial content before error
    }

    [Fact]
    public async Task MultipleSessions_AreIndependent()
    {
        // Arrange
        var session1 = await _sessionManager.CreateSessionAsync();
        var session2 = await _sessionManager.CreateSessionAsync();

        // Act
        var completion1Tcs = new TaskCompletionSource<bool>();
        var completion2Tcs = new TaskCompletionSource<bool>();

        _sessionManager.MessageAdded += (s, e) =>
        {
            if (e.SessionId == session1.Id && e.Message.Role == ChatRole.Assistant)
                completion1Tcs.TrySetResult(true);
            if (e.SessionId == session2.Id && e.Message.Role == ChatRole.Assistant)
                completion2Tcs.TrySetResult(true);
        };

        _mockService.FixedResponse = "Response for session 1";
        await _sessionManager.SendMessageAsync(session1.Id, "Message for session 1");
        await completion1Tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        _mockService.FixedResponse = "Response for session 2";
        await _sessionManager.SendMessageAsync(session2.Id, "Message for session 2");
        await completion2Tcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Assert
        var loaded1 = await _sessionManager.GetSessionAsync(session1.Id);
        var loaded2 = await _sessionManager.GetSessionAsync(session2.Id);

        Assert.Equal(2, loaded1!.Messages.Count);
        Assert.Equal(2, loaded2!.Messages.Count);
        Assert.Contains("Response for session 1", loaded1.Messages.Last().Content);
        Assert.Contains("Response for session 2", loaded2.Messages.Last().Content);
    }

    [Fact]
    public async Task DeleteSession_RemovesSessionAndData()
    {
        // Arrange
        var session = await _sessionManager.CreateSessionAsync();
        var completionTcs = new TaskCompletionSource<bool>();
        _sessionManager.MessageAdded += (s, e) =>
        {
            if (e.SessionId == session.Id && e.Message.Role == ChatRole.Assistant)
                completionTcs.TrySetResult(true);
        };

        await _sessionManager.SendMessageAsync(session.Id, "Test");
        await completionTcs.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Act
        await _sessionManager.DeleteSessionAsync(session.Id);

        // Assert
        var loaded = await _sessionManager.GetSessionAsync(session.Id);
        Assert.Null(loaded);

        var sessions = _sessionManager.GetSessions();
        Assert.DoesNotContain(sessions, s => s.Id == session.Id);
    }
}
