using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ellen.Launcher.Migrations
{
    /// <inheritdoc />
    public partial class AddCultivateEntryZzzMaterialFamilies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "ZzzAttributeMaterialId",
                table: "cultivate_entries",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzBossMaterialId",
                table: "cultivate_entries",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzComponentMaterialId",
                table: "cultivate_entries",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzProfessionMaterialId",
                table: "cultivate_entries",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzWeeklyBossMaterialId",
                table: "cultivate_entries",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ZzzAttributeMaterialId",
                table: "cultivate_entries");

            migrationBuilder.DropColumn(
                name: "ZzzBossMaterialId",
                table: "cultivate_entries");

            migrationBuilder.DropColumn(
                name: "ZzzComponentMaterialId",
                table: "cultivate_entries");

            migrationBuilder.DropColumn(
                name: "ZzzProfessionMaterialId",
                table: "cultivate_entries");

            migrationBuilder.DropColumn(
                name: "ZzzWeeklyBossMaterialId",
                table: "cultivate_entries");
        }
    }
}
