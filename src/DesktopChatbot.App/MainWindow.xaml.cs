using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesktopChatbot.App.ViewModels;

namespace DesktopChatbot.App;

public partial class MainWindow : Window
{
    private MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        // Auto-scroll to bottom when messages change
        MessagesScrollViewer.Loaded += (s, e) =>
        {
            var scrollViewer = s as ScrollViewer;
            if (scrollViewer != null)
            {
                scrollViewer.ScrollToEnd();
            }
        };
    }

    private void InputTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            if (_viewModel.SendCommand.CanExecute(null))
            {
                _viewModel.SendCommand.Execute(null);
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        // Stop any active generation when window closes
        if (_viewModel != null)
        {
            // Clean up if needed
        }
        base.OnClosed(e);
    }
}
