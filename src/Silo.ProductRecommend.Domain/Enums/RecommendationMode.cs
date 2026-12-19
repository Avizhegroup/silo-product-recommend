namespace Silo.ProductRecommend.Domain.Enums;

/// <summary>What the customer supplied (issue #1, section 9: text, image, or both).</summary>
public enum RecommendationMode
{
    TextOnly = 0,
    ImageOnly = 1,
    TextAndImage = 2
}
