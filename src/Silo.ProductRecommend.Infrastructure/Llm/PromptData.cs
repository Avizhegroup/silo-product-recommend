namespace Silo.ProductRecommend.Infrastructure.Llm;

/// <summary>Neutralises text that tries to close or forge the tagged data blocks of a prompt.</summary>
internal static class PromptData
{
    private static readonly string[] Tags =
        ["customer_request", "requirements", "candidates", "explanation_language"];

    public static string Escape(string value, int maxLength = 2000)
    {
        var text = value.Length <= maxLength ? value : value[..maxLength];

        // Repeat until stable: removing one tag can splice its neighbours into a NEW tag
        // ("<cus</customer_request>tomer_request>" becomes "<customer_request>" after one pass).
        string previous;
        do
        {
            previous = text;
            foreach (var tag in Tags)
            {
                text = text.Replace($"</{tag}>", string.Empty, StringComparison.OrdinalIgnoreCase)
                           .Replace($"<{tag}>", string.Empty, StringComparison.OrdinalIgnoreCase);
            }
        }
        while (!string.Equals(text, previous, StringComparison.Ordinal));

        return text;
    }

    public static string Language(string? configured) =>
        string.IsNullOrWhiteSpace(configured) || configured.Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? "same language as the customer's request (Persian if unclear)"
            : Escape(configured, 20);
}
