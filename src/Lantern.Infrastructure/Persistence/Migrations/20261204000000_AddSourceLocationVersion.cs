using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lantern.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// UX-6: records the source location schema version of each indexed file and page.
    /// Existing rows get 0 (indexed before UX-6). Nothing is re-crawled by this migration;
    /// administrators refresh source locations per crawler when they choose to.
    /// </summary>
    [DbContext(typeof(LanternDbContext))]
    [Migration("20261204000000_AddSourceLocationVersion")]
    public partial class AddSourceLocationVersion : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SourceLocationVersion",
                table: "CrawledFileStates",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SourceLocationVersion",
                table: "CrawledUrlStates",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "SourceLocationVersion", table: "CrawledFileStates");
            migrationBuilder.DropColumn(name: "SourceLocationVersion", table: "CrawledUrlStates");
        }
    }
}
