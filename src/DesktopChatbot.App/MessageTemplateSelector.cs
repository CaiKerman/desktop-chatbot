using System.Windows;
using System.Windows.Controls;
using DesktopChatbot.App.ViewModels;

namespace DesktopChatbot.App;

public class MessageTemplateSelector : DataTemplateSelector
{
    public DataTemplate UserTemplate { get; set; } = null!;
    public DataTemplate AssistantTemplate { get; set; } = null!;

    public override DataTemplate SelectTemplate(object item, DependencyObject container)
    {
        if (item is ChatMessageViewModel msg)
        {
            return msg.IsUser ? UserTemplate : AssistantTemplate;
        }
        return base.SelectTemplate(item, container);
    }
}
