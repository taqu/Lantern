using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lantern.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// UX-8: per-crawler permission for Desktop Helper launches, separate from HTTP document
    /// access. Existing crawlers get false (disabled) and nothing is re-crawled or re-indexed.
    /// </summary>
    [DbContext(typeof(LanternDbContext))]
    [Migration("20261205000000_AddFileCrawlerDesktopAccess")]
    public partial class AddFileCrawlerDesktopAccess : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowDesktopAccess",
                table: "FileCrawlerProfiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AllowDesktopAccess",
                table: "FileCrawlerProfiles");
        }
    }
}
