using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lantern.Infrastructure.Persistence.Migrations
{
    [DbContext(typeof(LanternDbContext))]
    [Migration("20261203100000_AddFileCrawlerDocumentAccess")]
    public partial class AddFileCrawlerDocumentAccess : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowDocumentAccess",
                table: "FileCrawlerProfiles",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_CrawledFileStates_DocumentId",
                table: "CrawledFileStates",
                column: "DocumentId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CrawledFileStates_DocumentId",
                table: "CrawledFileStates");

            migrationBuilder.DropColumn(
                name: "AllowDocumentAccess",
                table: "FileCrawlerProfiles");
        }
    }
}
