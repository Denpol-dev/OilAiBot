using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OilBot.Demo.Data;

public sealed class OilBotDbContextFactory : IDesignTimeDbContextFactory<OilBotDbContext>
{
    public OilBotDbContext CreateDbContext(string[] args)
    {
        var environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? "Development";

        var configuration = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = configuration.GetConnectionString("Postgres")
            ?? throw new InvalidOperationException("Connection string 'Postgres' is not configured.");

        var optionsBuilder = new DbContextOptionsBuilder<OilBotDbContext>();
        optionsBuilder.UseNpgsql(connectionString);

        return new OilBotDbContext(optionsBuilder.Options);
    }
}
