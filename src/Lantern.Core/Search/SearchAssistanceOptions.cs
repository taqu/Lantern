namespace Lantern.Core.Search;

public sealed class SearchAssistanceOptions
{
    public const string SectionName = "Search:Assistance";

    public bool Enabled { get; set; } = true;
    public AutocompleteAssistanceOptions Autocomplete { get; set; } = new();
    public HistoryAssistanceOptions History { get; set; } = new();
    public SpellingSuggestionAssistanceOptions SpellingSuggestions { get; set; } = new();
    public ZeroResultAssistanceOptions ZeroResultAssistance { get; set; } = new();

    public string? GetValidationError()
    {
        if (Autocomplete.DebounceMilliseconds is < 50 or > 2000)
            return $"{SectionName}:Autocomplete:DebounceMilliseconds must be between 50 and 2000.";
        if (Autocomplete.MinimumQueryLength is < 1 or > 20)
            return $"{SectionName}:Autocomplete:MinimumQueryLength must be between 1 and 20.";
        if (Autocomplete.CandidateLimit is < 1 or > 100)
            return $"{SectionName}:Autocomplete:CandidateLimit must be between 1 and 100.";
        if (Autocomplete.MaxSuggestions is < 1 or > 50)
            return $"{SectionName}:Autocomplete:MaxSuggestions must be between 1 and 50.";
        if (Autocomplete.RequestTimeoutMilliseconds is < 100 or > 10000)
            return $"{SectionName}:Autocomplete:RequestTimeoutMilliseconds must be between 100 and 10000.";
        if (Autocomplete.MaxQueryCharacters is < 1 or > 2000)
            return $"{SectionName}:Autocomplete:MaxQueryCharacters must be between 1 and 2000.";
        if (History.MaxEntries is < 0 or > 500)
            return $"{SectionName}:History:MaxEntries must be between 0 and 500.";
        if (History.MaxVisibleEntries is < 0 or > 50)
            return $"{SectionName}:History:MaxVisibleEntries must be between 0 and 50.";
        if (History.RetentionDays is < 1 or > 3650)
            return $"{SectionName}:History:RetentionDays must be between 1 and 3650.";
        return null;
    }
}

public sealed class AutocompleteAssistanceOptions
{
    public bool Enabled { get; set; } = true;
    public int MinimumQueryLength { get; set; } = 2;
    public int DebounceMilliseconds { get; set; } = 200;
    public int CandidateLimit { get; set; } = 30;
    public int MaxSuggestions { get; set; } = 8;
    public int RequestTimeoutMilliseconds { get; set; } = 1500;
    public int MaxQueryCharacters { get; set; } = 512;
}

public sealed class HistoryAssistanceOptions
{
    public bool Allowed { get; set; } = true;
    public bool DefaultEnabled { get; set; } = false;
    public int MaxEntries { get; set; } = 50;
    public int MaxVisibleEntries { get; set; } = 5;
    public int RetentionDays { get; set; } = 90;
}

public sealed class SpellingSuggestionAssistanceOptions
{
    public bool Enabled { get; set; } = false;
}

public sealed class ZeroResultAssistanceOptions
{
    public bool Enabled { get; set; } = true;
}
