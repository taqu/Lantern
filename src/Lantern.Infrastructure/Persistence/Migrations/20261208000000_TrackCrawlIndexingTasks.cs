using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Lantern.Infrastructure.Persistence.Migrations;

[DbContext(typeof(LanternDbContext))]
[Migration("20261208000000_TrackCrawlIndexingTasks")]
public sealed class TrackCrawlIndexingTasks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>("IndexingJobId", "CrawledFileStates", "TEXT", nullable: true);
        migrationBuilder.AddColumn<string>("IndexingStage", "CrawledFileStates", "TEXT", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>("IndexingTaskSubmittedAt", "CrawledFileStates", "TEXT", nullable: true);
        migrationBuilder.CreateIndex("IX_CrawledFileStates_IndexingJobId", "CrawledFileStates", "IndexingJobId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("IX_CrawledFileStates_IndexingJobId", "CrawledFileStates");
        migrationBuilder.DropColumn("IndexingJobId", "CrawledFileStates");
        migrationBuilder.DropColumn("IndexingStage", "CrawledFileStates");
        migrationBuilder.DropColumn("IndexingTaskSubmittedAt", "CrawledFileStates");
    }
}
