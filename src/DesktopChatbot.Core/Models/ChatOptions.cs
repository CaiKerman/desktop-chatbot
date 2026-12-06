namespace DesktopChatbot.Core.Models;

public class ChatOptions
{
    public string ProviderName { get; set; } = "mock";
    public string ModelName { get; set; } = "default";
    public string? ApiBaseUrl { get; set; }
    public string? ApiKey { get; set; }
    public double Temperature { get; set; } = 0.7;
    public int? MaxTokens { get; set; }
}
