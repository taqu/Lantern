using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Lantern.Infrastructure.Persistence.Migrations;

[DbContext(typeof(LanternDbContext))]
[Migration("20261203000000_RefreshSearchableDocumentContent")]
public sealed class RefreshSearchableDocumentContent : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Keep the current index available while normal crawler runs replace old projections.
        migrationBuilder.Sql("""
            UPDATE CrawledFileStates
            SET SyncStatus = 'PendingRetry', PendingMeilisearchTaskUid = NULL
            WHERE SyncStatus IN ('Indexed', 'IndexingPending', 'WaitingForEmbeddingReadiness');
            """);

        // The first fetch after upgrade needs a body even for a source that has not changed.
        migrationBuilder.Sql("""
            UPDATE CrawledUrlStates
            SET SyncStatus = 'PendingRetry', ETag = NULL, LastModified = NULL
            WHERE SyncStatus = 'Indexed';
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Crawlers recalculate these values as they process their sources.
    }
}
