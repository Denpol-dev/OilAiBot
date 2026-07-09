using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;
using OilAiBot.Data;
using OilAiBot.Entities;
using OilAiBot.Models;
using OilAiBot.Options;

namespace OilAiBot.Services;

public sealed class ManagerNotificationService(
    OilBotDbContext dbContext,
    IOptions<ManagerNotificationOptions> options,
    ILogger<ManagerNotificationService> logger) : IManagerNotificationService
{
    private const string StatusPending = "Pending";
    private const string StatusSent = "Sent";
    private const string StatusFailed = "Failed";
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(10);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNameCaseInsensitive = true
    };

    public async Task<ManagerLeadNotificationResult> SendOilSelectionLeadAsync(
        ManagerLeadContext context,
        CancellationToken cancellationToken)
    {
        var notificationOptions = options.Value;
        if (!notificationOptions.Enabled)
        {
            logger.LogInformation(
                "Manager notifications are disabled; oil selection lead email skipped for user {TelegramUserId}",
                context.TelegramUserId);

            return new ManagerLeadNotificationResult
            {
                IsSuccess = true
            };
        }

        var now = DateTimeOffset.UtcNow;
        var existingLead = await dbContext.ManagerLeads
            .AsNoTracking()
            .Where(lead => lead.TelegramUserId == context.TelegramUserId
                && lead.Status == StatusSent
                && lead.SentAt >= now.Subtract(DuplicateWindow))
            .OrderByDescending(lead => lead.SentAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (existingLead is not null)
        {
            logger.LogInformation(
                "Recent manager lead already sent; skipping duplicate email. User={TelegramUserId}, LeadId={LeadId}",
                context.TelegramUserId,
                existingLead.Id);

            return new ManagerLeadNotificationResult
            {
                IsSuccess = true,
                LeadId = existingLead.Id
            };
        }

        var managerEmails = GetManagerEmails(notificationOptions);
        if (managerEmails.Length == 0)
        {
            logger.LogWarning(
                "Manager notifications are enabled, but ManagerEmails is empty. User={TelegramUserId}",
                context.TelegramUserId);

            return new ManagerLeadNotificationResult
            {
                IsSuccess = false,
                ErrorMessage = "Manager notification emails are not configured."
            };
        }

        var lead = CreateLead(context, managerEmails, now);
        dbContext.ManagerLeads.Add(lead);
        await dbContext.SaveChangesAsync(cancellationToken);

        try
        {
            var message = BuildMessage(notificationOptions, managerEmails, context);
            await SendEmailAsync(notificationOptions, message, cancellationToken);

            lead.Status = StatusSent;
            lead.SentAt = DateTimeOffset.UtcNow;
            lead.UpdatedAt = lead.SentAt.Value;
            await dbContext.SaveChangesAsync(cancellationToken);

            logger.LogInformation(
                "Manager lead email sent. User={TelegramUserId}, LeadId={LeadId}, RecipientsCount={RecipientsCount}",
                context.TelegramUserId,
                lead.Id,
                managerEmails.Length);

            return new ManagerLeadNotificationResult
            {
                IsSuccess = true,
                LeadId = lead.Id
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            lead.Status = StatusFailed;
            lead.ErrorMessage = exception.Message;
            lead.UpdatedAt = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);

            logger.LogError(
                exception,
                "Failed to send manager lead email. User={TelegramUserId}, LeadId={LeadId}",
                context.TelegramUserId,
                lead.Id);

            return new ManagerLeadNotificationResult
            {
                IsSuccess = false,
                ErrorMessage = exception.Message,
                LeadId = lead.Id
            };
        }
    }

    private static ManagerLead CreateLead(
        ManagerLeadContext context,
        string[] managerEmails,
        DateTimeOffset now)
    {
        return new ManagerLead
        {
            TelegramUserId = context.TelegramUserId,
            TelegramUsername = TrimToNull(context.TelegramUsername),
            TelegramFirstName = TrimToNull(context.TelegramFirstName),
            TelegramLastName = TrimToNull(context.TelegramLastName),
            VehicleSummary = BuildVehicleSummary(context.Draft),
            ProductsJson = JsonSerializer.Serialize(context.SelectionResult.Products, JsonOptions),
            ClientMessage = TrimToNull(context.ClientMessage),
            ManagerEmails = string.Join(", ", managerEmails),
            Status = StatusPending,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    private static MimeMessage BuildMessage(
        ManagerNotificationOptions options,
        string[] managerEmails,
        ManagerLeadContext context)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(options.FromEmail));

        foreach (var email in managerEmails)
        {
            message.To.Add(MailboxAddress.Parse(email));
        }

        message.Subject = $"Новая заявка на подбор масла: {FormatValue(context.Draft.Brand)} {FormatValue(context.Draft.Model)} {FormatValue(context.Draft.Year)}";
        message.Body = new TextPart("plain")
        {
            Text = BuildEmailBody(context)
        };

        return message;
    }

    private static async Task SendEmailAsync(
        ManagerNotificationOptions options,
        MimeMessage message,
        CancellationToken cancellationToken)
    {
        using var smtpClient = new SmtpClient();
        var socketOptions = options.UseSsl
            ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTlsWhenAvailable;

        await smtpClient.ConnectAsync(options.SmtpHost, options.SmtpPort, socketOptions, cancellationToken);

        if (!string.IsNullOrWhiteSpace(options.Username))
        {
            await smtpClient.AuthenticateAsync(options.Username, options.Password, cancellationToken);
        }

        await smtpClient.SendAsync(message, cancellationToken);
        await smtpClient.DisconnectAsync(true, cancellationToken);
    }

    private static string BuildEmailBody(ManagerLeadContext context)
    {
        var builder = new StringBuilder();

        builder.AppendLine("Новая заявка на подбор масла");
        builder.AppendLine();
        builder.AppendLine("Клиент:");
        builder.AppendLine($"Telegram ID: {context.TelegramUserId}");
        builder.AppendLine($"Username: {FormatUsername(context.TelegramUsername)}");
        builder.AppendLine($"Имя: {FormatFullName(context.TelegramFirstName, context.TelegramLastName)}");
        builder.AppendLine();
        builder.AppendLine("Автомобиль:");
        builder.AppendLine($"Марка: {FormatValue(context.Draft.Brand)}");
        builder.AppendLine($"Модель: {FormatValue(context.Draft.Model)}");
        builder.AppendLine($"Год: {FormatValue(context.Draft.Year)}");
        builder.AppendLine($"Двигатель: {FormatEngine(context.Draft)}");
        builder.AppendLine($"Пробег: {FormatMileage(context.Draft.MileageKm)}");
        builder.AppendLine($"Режим: {FormatValue(context.Draft.Usage)}");
        builder.AppendLine();
        builder.AppendLine("Подобранные товары:");

        if (context.SelectionResult.Products.Count == 0)
        {
            builder.AppendLine("Товары не найдены.");
        }
        else
        {
            for (var index = 0; index < context.SelectionResult.Products.Count; index++)
            {
                var product = context.SelectionResult.Products[index];
                builder.AppendLine($"{index + 1}. {product.Name}");
                builder.AppendLine($"   Бренд: {FormatValue(product.Brand)}");
                builder.AppendLine($"   Вязкость: {FormatValue(product.Viscosity)}");
                builder.AppendLine($"   API: {FormatValue(product.ApiSpec)}");
                builder.AppendLine($"   ACEA: {FormatValue(product.AceaSpec)}");
                builder.AppendLine($"   ILSAC: {FormatValue(product.IlsacSpec)}");
                builder.AppendLine($"   WB: {FormatValue(product.WbUrl)}");
                builder.AppendLine($"   Ozon: {FormatValue(product.OzonUrl)}");
            }
        }

        builder.AppendLine();
        builder.AppendLine("Комментарий клиента:");
        builder.AppendLine(FormatValue(context.ClientMessage));
        builder.AppendLine();
        builder.AppendLine("Подбор предварительный. Нужно проверить совместимость и связаться с клиентом.");

        return builder.ToString();
    }

    private static string BuildVehicleSummary(VehicleDraft draft)
    {
        return $"{FormatValue(draft.Brand)} {FormatValue(draft.Model)}, {FormatValue(draft.Year)} год, двигатель {FormatEngine(draft)}, пробег {FormatMileage(draft.MileageKm)}, режим: {FormatValue(draft.Usage)}";
    }

    private static string[] GetManagerEmails(ManagerNotificationOptions options)
    {
        return options.ManagerEmails
            .Where(email => !string.IsNullOrWhiteSpace(email))
            .Select(email => email.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string FormatEngine(VehicleDraft draft)
    {
        if (!string.IsNullOrWhiteSpace(draft.Engine))
        {
            return draft.Engine;
        }

        return draft.EngineUnknown ? "не указан" : "не указано";
    }

    private static string FormatMileage(int? mileageKm)
    {
        return mileageKm.HasValue ? $"{mileageKm.Value} км" : "не указано";
    }

    private static string FormatUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return "не указано";
        }

        return username.StartsWith("@", StringComparison.Ordinal)
            ? username
            : $"@{username}";
    }

    private static string FormatFullName(string? firstName, string? lastName)
    {
        var fullName = string.Join(
            " ",
            new[] { firstName, lastName }.Where(value => !string.IsNullOrWhiteSpace(value)));

        return string.IsNullOrWhiteSpace(fullName) ? "не указано" : fullName;
    }

    private static string FormatValue<T>(T? value)
    {
        return value?.ToString() ?? "не указано";
    }

    private static string? TrimToNull(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
