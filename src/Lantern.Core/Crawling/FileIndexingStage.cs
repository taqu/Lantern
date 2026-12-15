namespace Lantern.Core.Crawling;

public static class FileIndexingStage
{
    public const string Parent = "Document upsert";
    public const string Prune = "Obsolete passage removal";
    public const string PartialPassages = "Partial passage upsert";
    public const string Passages = "Passage upsert";
    public const string PassagesAwaitingVerification = "Passage upsert awaiting vector verification";
    public const string DeletePassages = "Delete document passages";
    public const string DeleteParent = "Delete document";

    public static bool? IsPassageTask(string? stage) => stage switch
    {
        Parent or DeleteParent => false,
        null => null,
        _ => true
    };

    public static CrawlSyncStatus ConfirmedStatus(string? stage) => stage switch
    {
        null or Passages => CrawlSyncStatus.Indexed,
        DeletePassages or DeleteParent => CrawlSyncStatus.Deleting,
        _ => CrawlSyncStatus.ParentIndexed
    };
}
