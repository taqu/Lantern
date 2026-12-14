using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Lantern.Infrastructure.Persistence.Migrations;

[DbContext(typeof(LanternDbContext))]
[Migration("20261215000000_AddFileCrawlProgress")]
public sealed class AddFileCrawlProgress : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>("ActiveFiles", "CrawlerJobs", "INTEGER", nullable: false, defaultValue: 0L);
        migrationBuilder.AddColumn<long>("CanceledFiles", "CrawlerJobs", "INTEGER", nullable: false, defaultValue: 0L);
        migrationBuilder.AddColumn<long>("QueuedFiles", "CrawlerJobs", "INTEGER", nullable: false, defaultValue: 0L);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("ActiveFiles", "CrawlerJobs");
        migrationBuilder.DropColumn("CanceledFiles", "CrawlerJobs");
        migrationBuilder.DropColumn("QueuedFiles", "CrawlerJobs");
    }
}
