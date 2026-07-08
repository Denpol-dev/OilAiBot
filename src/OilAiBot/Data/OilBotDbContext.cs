using Microsoft.EntityFrameworkCore;
using OilAiBot.Entities;

namespace OilAiBot.Data;

public sealed class OilBotDbContext(DbContextOptions<OilBotDbContext> options) : DbContext(options)
{
    public DbSet<BotMessage> BotMessages => Set<BotMessage>();

    public DbSet<VehicleDraft> VehicleDrafts => Set<VehicleDraft>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureBotMessage(modelBuilder);
        ConfigureVehicleDraft(modelBuilder);
    }

    private static void ConfigureBotMessage(ModelBuilder modelBuilder)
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

    private static void ConfigureVehicleDraft(ModelBuilder modelBuilder)
    {
        var vehicleDraft = modelBuilder.Entity<VehicleDraft>();

        vehicleDraft.ToTable("VehicleDrafts");
        vehicleDraft.HasKey(draft => draft.Id);

        vehicleDraft.Property(draft => draft.TelegramUserId)
            .IsRequired();

        vehicleDraft.Property(draft => draft.Brand)
            .HasMaxLength(128);

        vehicleDraft.Property(draft => draft.Model)
            .HasMaxLength(128);

        vehicleDraft.Property(draft => draft.Engine)
            .HasMaxLength(128);

        vehicleDraft.Property(draft => draft.Usage)
            .HasMaxLength(64);

        vehicleDraft.Property(draft => draft.LastQuestion)
            .HasMaxLength(64);

        vehicleDraft.Property(draft => draft.CreatedAt)
            .IsRequired();

        vehicleDraft.Property(draft => draft.UpdatedAt)
            .IsRequired();

        vehicleDraft.HasIndex(draft => draft.TelegramUserId);
    }
}
