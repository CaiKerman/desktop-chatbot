using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DesktopChatbot.Core.Models;
using DesktopChatbot.Core.Services;

namespace DesktopChatbot.App.ViewModels;

public partial class MainViewModel : ObservableObject
{
    private readonly SessionManager _sessionManager;
    private string? _currentSessionId;
    private ChatSession? _currentSession;

    [ObservableProperty]
    private ObservableCollection<SessionItemViewModel> _sessions = new();

    [ObservableProperty]
    private ObservableCollection<ChatMessageViewModel> _messages = new();

    [ObservableProperty]
    private string _inputText = string.Empty;

    [ObservableProperty]
    private bool _isGenerating;

    [ObservableProperty]
    private string _currentSessionTitle = "新对话";

    [ObservableProperty]
    private SessionItemViewModel? _selectedSession;

    public ICommand SendCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand RetryCommand { get; }
    public ICommand NewSessionCommand { get; }
    public ICommand DeleteSessionCommand { get; }
    public ICommand SelectSessionCommand { get; }

    public MainViewModel()
    {
        _sessionManager = App.SessionManager;

        SendCommand = new AsyncRelayCommand(SendMessageAsync, CanSend);
        StopCommand = new RelayCommand(StopReply, () => IsGenerating);
        RetryCommand = new AsyncRelayCommand(RetryLastMessageAsync, CanRetry);
        NewSessionCommand = new AsyncRelayCommand(CreateNewSessionAsync);
        DeleteSessionCommand = new AsyncRelayCommand<string?>(DeleteSessionAsync);
        SelectSessionCommand = new AsyncRelayCommand<string?>(SelectSessionAsync);

        // Subscribe to session manager events
        _sessionManager.SessionListChanged += OnSessionListChanged;
        _sessionManager.MessageAdded += OnMessageAdded;
        _sessionManager.ReplyAttemptAdded += OnReplyAttemptAdded;
        _sessionManager.ReplyAttemptUpdated += OnReplyAttemptUpdated;

        // Load initial session list
        LoadSessions();
    }

    private void LoadSessions()
    {
        var sessions = _sessionManager.GetSessions();
        Application.Current.Dispatcher.Invoke(() =>
        {
            Sessions.Clear();
            foreach (var s in sessions)
            {
                Sessions.Add(SessionItemViewModel.FromSession(s));
            }
        });
    }

    private void OnSessionListChanged(object? sender, string e)
    {
        LoadSessions();
    }

    private void OnMessageAdded(object? sender, (string SessionId, ChatMessage Message) e)
    {
        if (e.SessionId != _currentSessionId) return;

        Application.Current.Dispatcher.Invoke(() =>
        {
            var vm = new ChatMessageViewModel
            {
                Id = e.Message.Id,
                Role = e.Message.Role,
                Content = e.Message.Content,
                CreatedAt = e.Message.CreatedAt
            };
            Messages.Add(vm);

            // If it's an assistant message, we're done generating
            if (e.Message.Role == ChatRole.Assistant)
            {
                IsGenerating = false;
                UpdateCommands();
            }
        });
    }

    private void OnReplyAttemptAdded(object? sender, (string SessionId, ReplyAttempt Attempt) e)
    {
        if (e.SessionId != _currentSessionId) return;

        Application.Current.Dispatcher.Invoke(() =>
        {
            IsGenerating = e.Attempt.Status == ReplyStatus.Generating;

            // Add a placeholder assistant message for streaming
            var existing = Messages.LastOrDefault(m => m.IsStreaming);
            if (existing == null)
            {
                var vm = new ChatMessageViewModel
                {
                    Id = e.Attempt.Id,
                    Role = ChatRole.Assistant,
                    Content = string.Empty,
                    CreatedAt = e.Attempt.StartedAt,
                    IsStreaming = true,
                    Status = e.Attempt.Status
                };
                Messages.Add(vm);
            }

            UpdateCommands();
        });
    }

    private void OnReplyAttemptUpdated(object? sender, (string SessionId, ReplyAttempt Attempt) e)
    {
        if (e.SessionId != _currentSessionId) return;

        Application.Current.Dispatcher.Invoke(() =>
        {
            // Find the streaming message and update it
            var streamingMsg = Messages.FirstOrDefault(m => m.Id == e.Attempt.Id && m.IsStreaming);
            if (streamingMsg != null)
            {
                streamingMsg.Content = e.Attempt.Content;
                streamingMsg.Status = e.Attempt.Status;
                streamingMsg.ErrorMessage = e.Attempt.ErrorMessage;

                if (e.Attempt.Status != ReplyStatus.Generating)
                {
                    streamingMsg.IsStreaming = false;
                    IsGenerating = false;
                }
            }
            else if (e.Attempt.Status == ReplyStatus.Generating)
            {
                // Fallback: find last assistant message
                var lastAssistant = Messages.LastOrDefault(m => m.IsAssistant && m.IsStreaming);
                if (lastAssistant != null)
                {
                    lastAssistant.Content = e.Attempt.Content;
                }
            }

            UpdateCommands();
        });
    }

    private bool CanSend() => !string.IsNullOrWhiteSpace(InputText) && !IsGenerating;

    private bool CanRetry()
    {
        if (_currentSession == null || IsGenerating) return false;
        var lastAttempt = _currentSession.GetActiveReplyAttempt();
        if (lastAttempt == null)
        {
            // Can retry if there's a user message without a completed reply
            var lastUserMsg = _currentSession.Messages.LastOrDefault(m => m.Role == ChatRole.User);
            if (lastUserMsg == null) return false;
            var hasAssistantAfter = _currentSession.Messages
                .SkipWhile(m => m.Id != lastUserMsg.Id)
                .Skip(1)
                .Any(m => m.Role == ChatRole.Assistant);
            return !hasAssistantAfter;
        }
        return lastAttempt.Status == ReplyStatus.Stopped || lastAttempt.Status == ReplyStatus.Failed;
    }

    private async Task SendMessageAsync()
    {
        if (_currentSessionId == null)
        {
            // Create a new session first
            await CreateNewSessionAsync();
        }

        if (string.IsNullOrWhiteSpace(InputText) || _currentSessionId == null) return;

        var text = InputText;
        InputText = string.Empty;
        IsGenerating = true;
        UpdateCommands();

        try
        {
            await _sessionManager.SendMessageAsync(_currentSessionId, text);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"发送失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            IsGenerating = false;
            UpdateCommands();
        }
    }

    private void StopReply()
    {
        if (_currentSessionId == null) return;
        _sessionManager.StopReply(_currentSessionId);
    }

    private async Task RetryLastMessageAsync()
    {
        if (_currentSessionId == null) return;

        IsGenerating = true;
        UpdateCommands();

        try
        {
            await _sessionManager.RetryLastMessageAsync(_currentSessionId);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"重试失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            IsGenerating = false;
            UpdateCommands();
        }
    }

    private async Task CreateNewSessionAsync()
    {
        var session = await _sessionManager.CreateSessionAsync();
        _currentSessionId = session.Id;
        _currentSession = session;
        CurrentSessionTitle = session.Title;

        Application.Current.Dispatcher.Invoke(() =>
        {
            Messages.Clear();
            SelectedSession = Sessions.FirstOrDefault(s => s.Id == session.Id);
        });

        IsGenerating = false;
        UpdateCommands();
    }

    private async Task SelectSessionAsync(string? sessionId)
    {
        if (string.IsNullOrEmpty(sessionId)) return;

        // Stop any active generation
        if (_currentSessionId != null)
        {
            _sessionManager.StopReply(_currentSessionId);
        }

        var session = await _sessionManager.GetSessionAsync(sessionId);
        if (session == null) return;

        _currentSessionId = session.Id;
        _currentSession = session;
        CurrentSessionTitle = session.Title;

        Application.Current.Dispatcher.Invoke(() =>
        {
            Messages.Clear();
            foreach (var msg in session.Messages)
            {
                Messages.Add(new ChatMessageViewModel
                {
                    Id = msg.Id,
                    Role = msg.Role,
                    Content = msg.Content,
                    CreatedAt = msg.CreatedAt
                });
            }

            // Check if there's an incomplete last reply
            var activeAttempt = session.GetActiveReplyAttempt();
            if (activeAttempt != null && activeAttempt.Status == ReplyStatus.Generating)
            {
                // Mark as stopped since we can't resume a previous generation
                activeAttempt.Status = ReplyStatus.Stopped;
                var lastMsg = Messages.LastOrDefault(m => m.IsAssistant);
                if (lastMsg != null)
                {
                    lastMsg.Status = ReplyStatus.Stopped;
                }
            }

            SelectedSession = Sessions.FirstOrDefault(s => s.Id == sessionId);
        });

        IsGenerating = false;
        UpdateCommands();
    }

    private async Task DeleteSessionAsync(string? sessionId)
    {
        if (string.IsNullOrEmpty(sessionId)) return;

        var result = MessageBox.Show("确定要删除这个对话吗？", "确认删除",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes) return;

        await _sessionManager.DeleteSessionAsync(sessionId);

        if (_currentSessionId == sessionId)
        {
            _currentSessionId = null;
            _currentSession = null;
            CurrentSessionTitle = "新对话";
            Application.Current.Dispatcher.Invoke(() =>
            {
                Messages.Clear();
                SelectedSession = null;
            });
        }
    }

    private void UpdateCommands()
    {
        ((AsyncRelayCommand)SendCommand).NotifyCanExecuteChanged();
        ((RelayCommand)StopCommand).NotifyCanExecuteChanged();
        ((AsyncRelayCommand)RetryCommand).NotifyCanExecuteChanged();
    }

    partial void OnInputTextChanged(string value)
    {
        UpdateCommands();
    }

    partial void OnSelectedSessionChanged(SessionItemViewModel? value)
    {
        if (value != null && value.Id != _currentSessionId)
        {
            _ = SelectSessionAsync(value.Id);
        }
    }
}
