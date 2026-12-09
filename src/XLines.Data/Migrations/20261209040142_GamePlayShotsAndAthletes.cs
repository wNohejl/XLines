using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace XLines.Data.Migrations
{
    /// <inheritdoc />
    public partial class GamePlayShotsAndAthletes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AssistAthleteId",
                table: "GamePlays",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoordX",
                table: "GamePlays",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CoordY",
                table: "GamePlays",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsShot",
                table: "GamePlays",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "PointsAttempted",
                table: "GamePlays",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ScoreValue",
                table: "GamePlays",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceAthleteId",
                table: "GamePlays",
                type: "character varying(32)",
                maxLength: 32,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AssistAthleteId",
                table: "GamePlays");

            migrationBuilder.DropColumn(
                name: "CoordX",
                table: "GamePlays");

            migrationBuilder.DropColumn(
                name: "CoordY",
                table: "GamePlays");

            migrationBuilder.DropColumn(
                name: "IsShot",
                table: "GamePlays");

            migrationBuilder.DropColumn(
                name: "PointsAttempted",
                table: "GamePlays");

            migrationBuilder.DropColumn(
                name: "ScoreValue",
                table: "GamePlays");

            migrationBuilder.DropColumn(
                name: "SourceAthleteId",
                table: "GamePlays");
        }
    }
}
