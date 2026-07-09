using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OilAiBot.Migrations
{
    /// <inheritdoc />
    [Migration("20260709120000_AddManagerLeads")]
    public partial class AddManagerLeads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ManagerLeads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TelegramUserId = table.Column<long>(type: "bigint", nullable: false),
                    TelegramUsername = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    TelegramFirstName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    TelegramLastName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    VehicleSummary = table.Column<string>(type: "text", nullable: false),
                    ProductsJson = table.Column<string>(type: "text", nullable: false),
                    ClientMessage = table.Column<string>(type: "text", nullable: true),
                    ManagerEmails = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ErrorMessage = table.Column<string>(type: "text", nullable: true),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ManagerLeads", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ManagerLeads_CreatedAt",
                table: "ManagerLeads",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ManagerLeads_SentAt",
                table: "ManagerLeads",
                column: "SentAt");

            migrationBuilder.CreateIndex(
                name: "IX_ManagerLeads_Status",
                table: "ManagerLeads",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ManagerLeads_TelegramUserId",
                table: "ManagerLeads",
                column: "TelegramUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ManagerLeads");
        }
    }
}
