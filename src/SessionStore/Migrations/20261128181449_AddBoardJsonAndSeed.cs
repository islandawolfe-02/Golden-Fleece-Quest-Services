using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Academy.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddBoardJsonAndSeed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BoardJson",
                table: "Sessions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "Seed",
                table: "Sessions",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BoardJson",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "Seed",
                table: "Sessions");
        }
    }
}
