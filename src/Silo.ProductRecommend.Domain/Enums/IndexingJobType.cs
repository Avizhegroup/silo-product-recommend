namespace Silo.ProductRecommend.Domain.Enums;

/// <summary>Why an indexing job was created.</summary>
public enum IndexingJobType
{
    /// <summary>The image has never been indexed.</summary>
    Initial = 0,

    /// <summary>The image changed, the model/version changed, or an administrator asked for it.</summary>
    Reindex = 1
}
