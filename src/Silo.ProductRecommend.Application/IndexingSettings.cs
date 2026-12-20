namespace Silo.ProductRecommend.Application;

/// <summary>Indexing behaviour and the expected identity of the embedding model. Bound from the "Indexing" section.</summary>
public sealed class IndexingSettings
{
    public string ModelId { get; set; } = string.Empty;
    public string ModelVersion { get; set; } = string.Empty;
    public int ExpectedDimensions { get; set; }
    public string Normalization { get; set; } = "L2";
    public string? PreprocessingConfig { get; set; }
    public int MaxAttempts { get; set; } = 5;
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromMinutes(10);
    public TimeSpan BaseRetryDelay { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>How often the Worker scans the image folder for new/changed/removed images. Zero disables the periodic scan.</summary>
    public TimeSpan ScanInterval { get; set; } = TimeSpan.FromHours(1);

    /// <summary>Returns human-readable configuration problems (empty when the settings are usable).</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(ModelId)) problems.Add("Indexing:ModelId is not configured.");
        if (string.IsNullOrWhiteSpace(ModelVersion)) problems.Add("Indexing:ModelVersion is not configured.");
        if (ExpectedDimensions <= 0) problems.Add("Indexing:ExpectedDimensions must be positive.");
        if (MaxAttempts < 1) problems.Add("Indexing:MaxAttempts must be at least 1.");
        if (LeaseDuration <= TimeSpan.Zero) problems.Add("Indexing:LeaseDuration must be positive.");
        if (ScanInterval < TimeSpan.Zero) problems.Add("Indexing:ScanInterval cannot be negative.");
        return problems;
    }
}
