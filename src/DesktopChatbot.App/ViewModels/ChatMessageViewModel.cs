using CommunityToolkit.Mvvm.ComponentModel;
using DesktopChatbot.Core.Models;

namespace DesktopChatbot.App.ViewModels;

public partial class ChatMessageViewModel : ObservableObject
{
    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    private ChatRole _role;

    [ObservableProperty]
    private string _content = string.Empty;

    [ObservableProperty]
    private DateTimeOffset _createdAt;

    [ObservableProperty]
    private bool _isStreaming;

    [ObservableProperty]
    private ReplyStatus? _status;

    [ObservableProperty]
    private string? _errorMessage;

    public string RoleLabel => Role == ChatRole.User ? "我" : "助手";

    public bool IsUser => Role == ChatRole.User;
    public bool IsAssistant => Role == ChatRole.Assistant;

    public string StatusText => Status switch
    {
        ReplyStatus.Generating => "生成中...",
        ReplyStatus.Completed => string.Empty,
        ReplyStatus.Stopped => "已停止",
        ReplyStatus.Failed => $"失败: {ErrorMessage}",
        _ => string.Empty
    };

    public bool ShowStatusIndicator => Status == ReplyStatus.Generating ||
                                        Status == ReplyStatus.Stopped ||
                                        Status == ReplyStatus.Failed;
}
