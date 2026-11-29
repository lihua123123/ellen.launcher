using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ellen.Launcher.Migrations
{
    /// <inheritdoc />
    public partial class AddCultivateProjectGame : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Game",
                table: "cultivate_projects",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Game",
                table: "cultivate_projects");
        }
    }
}
