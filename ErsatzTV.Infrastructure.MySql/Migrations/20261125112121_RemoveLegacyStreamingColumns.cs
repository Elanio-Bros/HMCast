using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ErsatzTV.Infrastructure.MySql.Migrations
{
    /// <inheritdoc />
    public partial class RemoveLegacyStreamingColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AllowBFrames",
                table: "FFmpegProfile");

            migrationBuilder.DropColumn(
                name: "NormalizeColors",
                table: "FFmpegProfile");

            migrationBuilder.DropColumn(
                name: "NormalizeFramerate",
                table: "FFmpegProfile");

            migrationBuilder.DropColumn(
                name: "PadMode",
                table: "FFmpegProfile");

            migrationBuilder.DropColumn(
                name: "QsvExtraHardwareFrames",
                table: "FFmpegProfile");

            migrationBuilder.DropColumn(
                name: "VideoProfile",
                table: "FFmpegProfile");

            migrationBuilder.DropColumn(
                name: "MusicVideoCreditsMode",
                table: "Channel");

            migrationBuilder.DropColumn(
                name: "MusicVideoCreditsTemplate",
                table: "Channel");

            migrationBuilder.DropColumn(
                name: "SongVideoMode",
                table: "Channel");

            migrationBuilder.DropColumn(
                name: "StreamingEngine",
                table: "Channel");

            migrationBuilder.DropColumn(
                name: "StreamingMode",
                table: "Channel");

            migrationBuilder.DropColumn(
                name: "TranscodeMode",
                table: "Channel");

            migrationBuilder.Sql("DELETE FROM ConfigElement WHERE Key IN ('ffmpeg.hls_direct.output_format', 'ffmpeg.default_mpegts_script', 'ffmpeg.segmenter.work_ahead_limit');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowBFrames",
                table: "FFmpegProfile",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "NormalizeColors",
                table: "FFmpegProfile",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "NormalizeFramerate",
                table: "FFmpegProfile",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "PadMode",
                table: "FFmpegProfile",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "QsvExtraHardwareFrames",
                table: "FFmpegProfile",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VideoProfile",
                table: "FFmpegProfile",
                type: "longtext",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "MusicVideoCreditsMode",
                table: "Channel",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "MusicVideoCreditsTemplate",
                table: "Channel",
                type: "longtext",
                nullable: true)
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<int>(
                name: "SongVideoMode",
                table: "Channel",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "StreamingEngine",
                table: "Channel",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "StreamingMode",
                table: "Channel",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "TranscodeMode",
                table: "Channel",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }
    }
}
