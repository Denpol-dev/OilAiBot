using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OilAiBot.Migrations
{
    /// <inheritdoc />
    public partial class AddVehicleDraftEngineUnknown : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EngineUnknown",
                table: "VehicleDrafts",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EngineUnknown",
                table: "VehicleDrafts");
        }
    }
}
