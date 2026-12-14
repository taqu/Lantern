namespace Lantern.Crawling.Files;

public enum FileSyncOutcome
{
    Unchanged,
    Indexed,
    Updated,
    Failed,
    Skipped,
    Unresolved
}
