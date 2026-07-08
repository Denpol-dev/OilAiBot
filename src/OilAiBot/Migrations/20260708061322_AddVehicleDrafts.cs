using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OilAiBot.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleDrafts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "VehicleDrafts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TelegramUserId = table.Column<long>(type: "bigint", nullable: false),
                    Brand = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Model = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    Year = table.Column<int>(type: "integer", nullable: true),
                    Engine = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    MileageKm = table.Column<int>(type: "integer", nullable: true),
                    Usage = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    LastQuestion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VehicleDrafts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VehicleDrafts_TelegramUserId",
                table: "VehicleDrafts",
                column: "TelegramUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "VehicleDrafts");
        }
    }
}
