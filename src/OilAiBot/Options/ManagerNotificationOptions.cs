namespace OilAiBot.Options;

public sealed class ManagerNotificationOptions
{
    public const string SectionName = "ManagerNotifications";

    public bool Enabled { get; set; }

    public string[] ManagerEmails { get; set; } = [];

    public string FromEmail { get; set; } = string.Empty;

    public string SmtpHost { get; set; } = string.Empty;

    public int SmtpPort { get; set; }

    public bool UseSsl { get; set; }

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;
}
