using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErsatzTV.Infrastructure.MySql.Migrations
{
    /// <inheritdoc />
    public partial class AddPlayoutEnhancements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CompletedAt",
                table: "Playout",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<TimeSpan>(
                name: "DailyEndTime",
                table: "Playout",
                type: "time(6)",
                nullable: true);

            migrationBuilder.AddColumn<TimeSpan>(
                name: "DailyStartTime",
                table: "Playout",
                type: "time(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Folder",
                table: "Playout",
                type: "longtext",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "FolderLibraryId",
                table: "Playout",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PlaybackOrder",
                table: "Playout",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "WindowEndBehavior",
                table: "Playout",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CompletedAt",
                table: "Playout");

            migrationBuilder.DropColumn(
                name: "DailyEndTime",
                table: "Playout");

            migrationBuilder.DropColumn(
                name: "DailyStartTime",
                table: "Playout");

            migrationBuilder.DropColumn(
                name: "Folder",
                table: "Playout");

            migrationBuilder.DropColumn(
                name: "FolderLibraryId",
                table: "Playout");

            migrationBuilder.DropColumn(
                name: "PlaybackOrder",
                table: "Playout");

            migrationBuilder.DropColumn(
                name: "WindowEndBehavior",
                table: "Playout");
        }
    }
}
