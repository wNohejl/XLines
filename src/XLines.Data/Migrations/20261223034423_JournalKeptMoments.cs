using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace XLines.Data.Migrations
{
    /// <inheritdoc />
    public partial class JournalKeptMoments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "KeptMoments",
                table: "JournalEntries",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "KeptMoments",
                table: "JournalEntries");
        }
    }
}
