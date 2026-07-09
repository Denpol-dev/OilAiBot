using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OilAiBot.Migrations
{
    /// <inheritdoc />
    public partial class AddOilSelectionSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OilSelectionSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TelegramUserId = table.Column<long>(type: "bigint", nullable: false),
                    VehicleSummary = table.Column<string>(type: "text", nullable: false),
                    RecommendationNote = table.Column<string>(type: "text", nullable: false),
                    ProductsJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OilSelectionSessions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OilSelectionSessions_TelegramUserId",
                table: "OilSelectionSessions",
                column: "TelegramUserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OilSelectionSessions");
        }
    }
}
