using Microsoft.EntityFrameworkCore;
using OilBot.Demo.Entities;

namespace OilBot.Demo.Data;

public sealed class OilBotDbContext(DbContextOptions<OilBotDbContext> options) : DbContext(options)
{
    public DbSet<BotMessage> BotMessages => Set<BotMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var botMessage = modelBuilder.Entity<BotMessage>();

        botMessage.ToTable("BotMessages");
        botMessage.HasKey(message => message.Id);

        botMessage.Property(message => message.Role)
            .IsRequired()
            .HasMaxLength(32);

        botMessage.Property(message => message.Text)
            .IsRequired();

        botMessage.Property(message => message.CreatedAt)
            .IsRequired();

        botMessage.HasIndex(message => message.TelegramUserId);
        botMessage.HasIndex(message => message.CreatedAt);
    }
}
