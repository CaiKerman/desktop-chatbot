using DesktopChatbot.Adapters.Mock;
using DesktopChatbot.Core.Models;

namespace DesktopChatbot.Tests;

public class MockChatServiceTests
{
    private readonly MockChatService _service;
    private readonly ChatOptions _options;

    public MockChatServiceTests()
    {
        _service = new MockChatService
        {
            ChunkDelayMs = 5,
            ChunkSize = 3,
            FixedResponse = "Hello world!"
        };
        _options = new ChatOptions { ProviderName = "mock" };
    }

    [Fact]
    public async Task SendChatAsync_ReturnsFullResponse()
    {
        // Arrange
        var messages = new[] { new ChatMessage { Role = ChatRole.User, Content = "Hi" } };
        var deltas = new List<string>();

        // Act
        var result = await _service.SendChatAsync(
            messages,
            _options,
            delta => { deltas.Add(delta); return Task.CompletedTask; },
            CancellationToken.None);

        // Assert
        Assert.Equal("Hello world!", result);
        Assert.True(deltas.Count > 1, "Should have multiple chunks");
        Assert.Equal("Hello world!", string.Join("", deltas));
    }

    [Fact]
    public async Task SendChatAsync_StreamsInCorrectChunkSize()
    {
        // Arrange
        _service.ChunkSize = 5;
        _service.FixedResponse = "1234567890";
        var messages = new[] { new ChatMessage { Role = ChatRole.User, Content = "Hi" } };
        var deltas = new List<string>();

        // Act
        await _service.SendChatAsync(
            messages,
            _options,
            delta => { deltas.Add(delta); return Task.CompletedTask; },
            CancellationToken.None);

        // Assert - each chunk should be at most ChunkSize
        foreach (var delta in deltas)
        {
            Assert.True(delta.Length <= 5, $"Chunk '{delta}' exceeds size 5");
        }
        Assert.Equal("1234567890", string.Join("", deltas));
    }

    [Fact]
    public async Task SendChatAsync_Cancellation_StopsEarly()
    {
        // Arrange
        _service.ChunkDelayMs = 100;
        _service.ChunkSize = 1;
        _service.FixedResponse = new string('x', 20);
        var messages = new[] { new ChatMessage { Role = ChatRole.User, Content = "Hi" } };

        using var cts = new CancellationTokenSource();
        var deltaCount = 0;

        // Act
        var task = _service.SendChatAsync(
            messages,
            _options,
            delta => { Interlocked.Increment(ref deltaCount); return Task.CompletedTask; },
            cts.Token);

        await Task.Delay(150); // let a few chunks through
        cts.Cancel();

        // Assert - TaskCanceledException is a subclass of OperationCanceledException
        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.NotNull(ex);
        Assert.True(deltaCount < 20, $"Should have been cancelled before all chunks, got {deltaCount}");
    }

    [Fact]
    public async Task SendChatAsync_IgnoreCancellation_CompletesDespiteCancellation()
    {
        // Arrange
        _service.ChunkDelayMs = 20;
        _service.ChunkSize = 2;
        _service.FixedResponse = "abcdef";
        _service.IgnoreCancellation = true;
        var messages = new[] { new ChatMessage { Role = ChatRole.User, Content = "Hi" } };

        using var cts = new CancellationTokenSource();

        // Act
        var task = _service.SendChatAsync(
            messages,
            _options,
            _ => Task.CompletedTask,
            cts.Token);

        cts.CancelAfter(10);

        // Assert - should complete successfully despite cancellation
        var result = await task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("abcdef", result);
    }

    [Fact]
    public async Task SendChatAsync_SimulatedError_ThrowsAtCorrectProgress()
    {
        // Arrange
        _service.ChunkDelayMs = 5;
        _service.ChunkSize = 1;
        _service.FixedResponse = "abcdefghij"; // 10 chars
        _service.SimulatedError = new ApplicationException("Simulated failure");
        _service.ErrorAtProgress = 0.5; // fail at 50%

        var messages = new[] { new ChatMessage { Role = ChatRole.User, Content = "Hi" } };
        var receivedChars = 0;

        // Act & Assert
        var ex = await Assert.ThrowsAsync<ApplicationException>(() =>
            _service.SendChatAsync(
                messages,
                _options,
                delta => { receivedChars += delta.Length; return Task.CompletedTask; },
                CancellationToken.None));

        Assert.Equal("Simulated failure", ex.Message);
        // Should have received about 5 characters before the error
        Assert.True(receivedChars >= 3 && receivedChars <= 7,
            $"Expected ~5 chars before error, got {receivedChars}");
    }

    [Fact]
    public async Task SendChatAsync_InitialDelay_WaitsBeforeFirstChunk()
    {
        // Arrange
        _service.ChunkDelayMs = 1;
        _service.ChunkSize = 100; // one chunk
        _service.FixedResponse = "test";
        _service.InitialDelayMs = 100;
        var messages = new[] { new ChatMessage { Role = ChatRole.User, Content = "Hi" } };

        var startTime = DateTimeOffset.Now;
        string? firstDeltaTime = null;

        // Act
        await _service.SendChatAsync(
            messages,
            _options,
            delta =>
            {
                if (firstDeltaTime == null)
                    firstDeltaTime = (DateTimeOffset.Now - startTime).TotalMilliseconds.ToString("F0");
                return Task.CompletedTask;
            },
            CancellationToken.None);

        // Assert
        Assert.NotNull(firstDeltaTime);
        Assert.True(double.Parse(firstDeltaTime) >= 50,
            $"First delta arrived too early: {firstDeltaTime}ms, expected at least ~100ms");
    }

    [Fact]
    public async Task TestConnectionAsync_ReturnsTrue()
    {
        // Act
        var result = await _service.TestConnectionAsync(_options, CancellationToken.None);

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void ProviderName_IsMock()
    {
        Assert.Equal("mock", _service.ProviderName);
    }

    [Fact]
    public async Task SendChatAsync_EchoResponse_WhenNoFixedResponse()
    {
        // Arrange
        _service.FixedResponse = null;
        var messages = new[] { new ChatMessage { Role = ChatRole.User, Content = "Echo test message" } };

        // Act
        var result = await _service.SendChatAsync(
            messages,
            _options,
            _ => Task.CompletedTask,
            CancellationToken.None);

        // Assert
        Assert.Contains("Echo test message", result);
        Assert.Contains("模拟回复", result);
    }
}
