using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace XLines.Data.Migrations
{
    /// <inheritdoc />
    public partial class GamecastInterest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GamecastInterests",
                columns: table => new
                {
                    GameId = table.Column<int>(type: "integer", nullable: false),
                    Holder = table.Column<string>(type: "character varying(96)", maxLength: 96, nullable: false),
                    Until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GamecastInterests", x => new { x.GameId, x.Holder });
                    table.ForeignKey(
                        name: "FK_GamecastInterests_Games_GameId",
                        column: x => x.GameId,
                        principalTable: "Games",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GamecastInterests");
        }
    }
}
