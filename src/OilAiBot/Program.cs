using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OilAiBot.Data;
using OilAiBot.Integrations.Ollama;
using OilAiBot.Options;
using OilAiBot.Services;
using Telegram.Bot;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<TelegramOptions>(
    builder.Configuration.GetSection(TelegramOptions.SectionName));
builder.Services.Configure<OllamaOptions>(
    builder.Configuration.GetSection(OllamaOptions.SectionName));
builder.Services.Configure<ManagerNotificationOptions>(
    builder.Configuration.GetSection(ManagerNotificationOptions.SectionName));

var postgresConnectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("Connection string 'Postgres' is not configured.");

builder.Services.AddDbContext<OilBotDbContext>(options =>
    options.UseNpgsql(postgresConnectionString));

builder.Services.AddHttpClient<ICarInfoParser, OllamaCarInfoParser>((serviceProvider, httpClient) =>
{
    var ollamaOptions = serviceProvider.GetRequiredService<IOptions<OllamaOptions>>().Value;

    if (string.IsNullOrWhiteSpace(ollamaOptions.BaseUrl))
    {
        throw new InvalidOperationException("Ollama BaseUrl is not configured.");
    }

    httpClient.BaseAddress = new Uri(ollamaOptions.BaseUrl.TrimEnd('/') + "/");
});

builder.Services.AddHttpClient<IAssistantReplyWriter, OllamaAssistantReplyWriter>((serviceProvider, httpClient) =>
{
    var ollamaOptions = serviceProvider.GetRequiredService<IOptions<OllamaOptions>>().Value;

    if (string.IsNullOrWhiteSpace(ollamaOptions.BaseUrl))
    {
        throw new InvalidOperationException("Ollama BaseUrl is not configured.");
    }

    httpClient.BaseAddress = new Uri(ollamaOptions.BaseUrl.TrimEnd('/') + "/");
});

builder.Services.AddHttpClient<IProductImportService, ProductImportService>();
builder.Services.AddHttpClient<IVinDecoderService, VinDecoderService>(httpClient =>
    {
        httpClient.BaseAddress = new Uri("https://vpic.nhtsa.dot.gov/");
    })
    .RemoveAllLoggers();
builder.Services.AddScoped<IVehicleDraftService, VehicleDraftService>();
builder.Services.AddScoped<IOilSelectionService, OilSelectionService>();
builder.Services.AddScoped<IOilSelectionSessionService, OilSelectionSessionService>();
builder.Services.AddScoped<IManagerNotificationService, ManagerNotificationService>();
builder.Services.AddScoped<IDialogService, DialogService>();

builder.Services.AddSingleton<ITelegramBotClient>(serviceProvider =>
{
    var telegramOptions = serviceProvider.GetRequiredService<IOptions<TelegramOptions>>().Value;

    if (string.IsNullOrWhiteSpace(telegramOptions.BotToken)
        || telegramOptions.BotToken == "PUT_TOKEN_HERE")
    {
        throw new InvalidOperationException(
            "Telegram bot token is not configured. Set Telegram:BotToken before running the bot.");
    }

    return new TelegramBotClient(telegramOptions.BotToken);
});

builder.Services.AddHostedService<TelegramBotWorker>();

var host = builder.Build();

await ApplyDatabaseMigrationsAsync(host);

var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("OilAiBot");
logger.LogInformation("Application started");

await host.RunAsync();

static async Task ApplyDatabaseMigrationsAsync(IHost host)
{
    using var scope = host.Services.CreateScope();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
        .CreateLogger("DatabaseMigration");
    var dbContext = scope.ServiceProvider.GetRequiredService<OilBotDbContext>();

    logger.LogInformation("Applying database migrations");
    await dbContext.Database.MigrateAsync();
    logger.LogInformation("Database migrations applied");
}
