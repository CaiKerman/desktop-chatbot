using CommunityToolkit.Mvvm.ComponentModel;
using DesktopChatbot.Core.Models;

namespace DesktopChatbot.App.ViewModels;

public partial class SessionItemViewModel : ObservableObject
{
    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private DateTimeOffset _updatedAt;

    [ObservableProperty]
    private bool _isSelected;

    public static SessionItemViewModel FromSession(ChatSession session)
    {
        return new SessionItemViewModel
        {
            Id = session.Id,
            Title = session.Title,
            UpdatedAt = session.UpdatedAt
        };
    }
}
