using System.IO;
using System.Windows;
using DesktopChatbot.Adapters.Mock;
using DesktopChatbot.Adapters.OpenAI;
using DesktopChatbot.Core.Abstractions;
using DesktopChatbot.Core.Models;
using DesktopChatbot.Core.Services;
using DesktopChatbot.Storage.Sqlite;
using DesktopChatbot.App.ViewModels;

namespace DesktopChatbot.App;

public partial class App : Application
{
    public static SessionManager SessionManager { get; private set; } = null!;
    public static IChatService ChatService { get; private set; } = null!;
    public static ISessionStorage Storage { get; private set; } = null!;
    public static ChatOptions CurrentOptions { get; private set; } = null!;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Setup storage
        var appDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DesktopChatbot");
        var dbPath = Path.Combine(appDataPath, "chatbot.db");
        Storage = new SqliteSessionStorage(dbPath);

        // Setup chat service - default to mock for development
        // Can be switched to OpenAIChatService via settings
        ChatService = new MockChatService();

        CurrentOptions = new ChatOptions
        {
            ProviderName = "mock",
            ModelName = "mock-model",
            Temperature = 0.7
        };

        // Setup session manager
        SessionManager = new SessionManager(ChatService, Storage);
        SessionManager.DefaultOptions = CurrentOptions;

        try
        {
            await SessionManager.InitializeAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"初始化失败: {ex.Message}", "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        // Create main window
        var mainWindow = new MainWindow();
        mainWindow.Show();
    }

    /// <summary>
    /// Switches the active chat service provider.
    /// </summary>
    public static void SwitchChatService(string providerName, ChatOptions options)
    {
        IChatService newService = providerName switch
        {
            "openai" => new OpenAIChatService(),
            _ => new MockChatService()
        };

        ChatService = newService;
        CurrentOptions = options;

        // Update session manager options
        SessionManager.DefaultOptions = options;
    }
}
