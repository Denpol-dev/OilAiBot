using Microsoft.EntityFrameworkCore;
using OilAiBot.Entities;

namespace OilAiBot.Data;

public sealed class OilBotDbContext(DbContextOptions<OilBotDbContext> options) : DbContext(options)
{
    public DbSet<BotMessage> BotMessages => Set<BotMessage>();

    public DbSet<VehicleDraft> VehicleDrafts => Set<VehicleDraft>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<OilSelectionSession> OilSelectionSessions => Set<OilSelectionSession>();

    public DbSet<ManagerLead> ManagerLeads => Set<ManagerLead>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureBotMessage(modelBuilder);
        ConfigureVehicleDraft(modelBuilder);
        ConfigureProduct(modelBuilder);
        ConfigureOilSelectionSession(modelBuilder);
        ConfigureManagerLead(modelBuilder);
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

        vehicleDraft.Property(draft => draft.EngineUnknown)
            .IsRequired();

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

    private static void ConfigureProduct(ModelBuilder modelBuilder)
    {
        var product = modelBuilder.Entity<Product>();

        product.ToTable("Products");
        product.HasKey(item => item.Id);

        product.Property(item => item.ExternalId)
            .IsRequired()
            .HasMaxLength(256);

        product.Property(item => item.Name)
            .IsRequired()
            .HasMaxLength(512);

        product.Property(item => item.Brand)
            .HasMaxLength(128);

        product.Property(item => item.Category)
            .HasMaxLength(128);

        product.Property(item => item.Sku)
            .HasMaxLength(128);

        product.Property(item => item.Source)
            .HasMaxLength(128);

        product.Property(item => item.Viscosity)
            .HasMaxLength(32);

        product.Property(item => item.ApiSpec)
            .HasMaxLength(64);

        product.Property(item => item.AceaSpec)
            .HasMaxLength(64);

        product.Property(item => item.IlsacSpec)
            .HasMaxLength(64);

        product.Property(item => item.CreatedAt)
            .IsRequired();

        product.Property(item => item.UpdatedAt)
            .IsRequired();

        product.HasIndex(item => item.ExternalId)
            .IsUnique();

        product.HasIndex(item => item.Name);
        product.HasIndex(item => item.Brand);
        product.HasIndex(item => item.Category);
        product.HasIndex(item => item.Viscosity);
    }

    private static void ConfigureOilSelectionSession(ModelBuilder modelBuilder)
    {
        var session = modelBuilder.Entity<OilSelectionSession>();

        session.ToTable("OilSelectionSessions");
        session.HasKey(item => item.Id);

        session.Property(item => item.TelegramUserId)
            .IsRequired();

        session.Property(item => item.VehicleSummary)
            .IsRequired();

        session.Property(item => item.RecommendationNote)
            .IsRequired();

        session.Property(item => item.ProductsJson)
            .IsRequired();

        session.Property(item => item.CreatedAt)
            .IsRequired();

        session.Property(item => item.UpdatedAt)
            .IsRequired();

        session.HasIndex(item => item.TelegramUserId)
            .IsUnique();
    }

    private static void ConfigureManagerLead(ModelBuilder modelBuilder)
    {
        var lead = modelBuilder.Entity<ManagerLead>();

        lead.ToTable("ManagerLeads");
        lead.HasKey(item => item.Id);

        lead.Property(item => item.TelegramUserId)
            .IsRequired();

        lead.Property(item => item.TelegramUsername)
            .HasMaxLength(128);

        lead.Property(item => item.TelegramFirstName)
            .HasMaxLength(128);

        lead.Property(item => item.TelegramLastName)
            .HasMaxLength(128);

        lead.Property(item => item.VehicleSummary)
            .IsRequired();

        lead.Property(item => item.ProductsJson)
            .IsRequired();

        lead.Property(item => item.ManagerEmails)
            .IsRequired();

        lead.Property(item => item.Status)
            .IsRequired()
            .HasMaxLength(64);

        lead.Property(item => item.CreatedAt)
            .IsRequired();

        lead.Property(item => item.UpdatedAt)
            .IsRequired();

        lead.HasIndex(item => item.TelegramUserId);
        lead.HasIndex(item => item.Status);
        lead.HasIndex(item => item.CreatedAt);
        lead.HasIndex(item => item.SentAt);
    }
}
