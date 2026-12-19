using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace XLines.Data.Migrations
{
    /// <inheritdoc />
    public partial class YardsAfterCatchClubColoursLastPlayAthletes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AlternateColor",
                table: "Teams",
                type: "character varying(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Color",
                table: "Teams",
                type: "character varying(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LastPlayAthletes",
                table: "Games",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "YardsAfterCatch",
                table: "GamePlays",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AlternateColor",
                table: "Teams");

            migrationBuilder.DropColumn(
                name: "Color",
                table: "Teams");

            migrationBuilder.DropColumn(
                name: "LastPlayAthletes",
                table: "Games");

            migrationBuilder.DropColumn(
                name: "YardsAfterCatch",
                table: "GamePlays");
        }
    }
}
