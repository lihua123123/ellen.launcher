using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ellen.Launcher.Migrations
{
    /// <inheritdoc />
    public partial class AddZzzSkillLevels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillAttackFrom",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillAttackTo",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillChainFrom",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillChainTo",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillCoreFrom",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillCoreTo",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillDodgeFrom",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillDodgeTo",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillSpecialFrom",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillSpecialTo",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillSupportFrom",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "ZzzSkillSupportTo",
                table: "cultivate_entry_level_informations",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0u);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ZzzSkillAttackFrom",
                table: "cultivate_entry_level_informations");

            migrationBuilder.DropColumn(
                name: "ZzzSkillAttackTo",
                table: "cultivate_entry_level_informations");

            migrationBuilder.DropColumn(
                name: "ZzzSkillChainFrom",
                table: "cultivate_entry_level_informations");

            migrationBuilder.DropColumn(
                name: "ZzzSkillChainTo",
                table: "cultivate_entry_level_informations");

            migrationBuilder.DropColumn(
                name: "ZzzSkillCoreFrom",
                table: "cultivate_entry_level_informations");

            migrationBuilder.DropColumn(
                name: "ZzzSkillCoreTo",
                table: "cultivate_entry_level_informations");

            migrationBuilder.DropColumn(
                name: "ZzzSkillDodgeFrom",
                table: "cultivate_entry_level_informations");

            migrationBuilder.DropColumn(
                name: "ZzzSkillDodgeTo",
                table: "cultivate_entry_level_informations");

            migrationBuilder.DropColumn(
                name: "ZzzSkillSpecialFrom",
                table: "cultivate_entry_level_informations");

            migrationBuilder.DropColumn(
                name: "ZzzSkillSpecialTo",
                table: "cultivate_entry_level_informations");

            migrationBuilder.DropColumn(
                name: "ZzzSkillSupportFrom",
                table: "cultivate_entry_level_informations");

            migrationBuilder.DropColumn(
                name: "ZzzSkillSupportTo",
                table: "cultivate_entry_level_informations");
        }
    }
}
