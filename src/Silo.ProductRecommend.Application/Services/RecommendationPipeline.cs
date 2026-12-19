using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Application.Services;

public sealed record PipelineResult(
    RecommendationMode Mode,
    SearchRequirements? Requirements,
    RecommendationFilters AppliedFilters,
    IReadOnlyList<RecommendedProductDto> Products,
    int TotalCandidates,
    IReadOnlyList<string> Warnings,
    bool UsedRerank,
    RecommendationTimingsDto Timings);

public static class PipelineWarnings
{
    public const string RequirementsFailed = "requirements_extraction_failed";
    public const string RerankFailed = "rerank_failed";
}

/// <summary>
/// The bounded, deterministic recommendation workflow (issue #1, sections 8-9):
/// requirements (LLM, optional) -> embeddings -> vector search -> aggregation/fusion -> SQL hard filters ->
/// re-rank shortlist (LLM, optional) -> response. The LLM steps can only improve a result that retrieval already
/// produced: if they fail, the request degrades to plain retrieval instead of failing.
/// </summary>
public sealed class RecommendationPipeline(
    IMultimodalEmbeddingService embeddings,
    IVectorSearchRepository vectors,
    ICatalogRepository catalog,
    IProductImageRepository images,
    IRequirementsExtractor requirementsExtractor,
    ICandidateReranker reranker,
    IndexingSettings indexing,
    RecommendationSettings settings,
    TimeProvider clock)
{
    private sealed record Candidate(
        long ProductId, double Score, double Relevance, long BestImageId);

    public async Task<PipelineResult> ExecuteAsync(PipelineInput rawInput, CancellationToken ct)
    {
        var input = RecommendationInputValidator.Validate(rawInput, settings);
        var totalStart = clock.GetTimestamp();
        var warnings = new List<string>();
        double embeddingMs = 0, retrievalMs = 0, llmMs = 0;

        var hasText = input.QueryText is not null;
        var hasImage = input.QueryImage is not null;
        var mode = hasText && hasImage ? RecommendationMode.TextAndImage : hasText ? RecommendationMode.TextOnly : RecommendationMode.ImageOnly;
        var language = settings.ExplanationLanguage;

        // 1. Requirements (optional LLM step).
        SearchRequirements? requirements = null;
        if (input.UseLlm && settings.EnableRequirementsExtraction && (hasText || settings.AnalyzeImageOnlyRequests))
        {
            var start = clock.GetTimestamp();
            try
            {
                requirements = await requirementsExtractor.ExtractAsync(
                    new RequirementsRequest(input.QueryText, input.QueryImage, input.QueryImageMime, language), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception)
            {
                warnings.Add(PipelineWarnings.RequirementsFailed);
            }

            llmMs += clock.GetElapsedTime(start).TotalMilliseconds;
        }

        var filters = FilterMerger.Merge(input.Filters, requirements);

        // 2. Embeddings. Failures here are NOT degradable: without a vector there is nothing to retrieve.
        float[]? textVector = null, imageVector = null;
        var embedStart = clock.GetTimestamp();
        var textTask = hasText ? EmbedTextAsync(input.QueryText!, ct) : null;
        var imageTask = hasImage ? EmbedImageAsync(input.QueryImage!, input.QueryImageMime!, ct) : null;
        if (textTask is not null) textVector = await textTask;
        if (imageTask is not null) imageVector = await imageTask;
        embeddingMs += clock.GetElapsedTime(embedStart).TotalMilliseconds;

        // 3. Vector search + aggregation per product (best image of each product).
        var retrievalStart = clock.GetTimestamp();
        var textHits = textVector is null ? null : await SearchAsync(textVector, ct);
        var imageHits = imageVector is null ? null : await SearchAsync(imageVector, ct);

        var candidates = Combine(textHits, imageHits);

        // 4. Hard constraints in SQL; authoritative facts come from the catalogue only.
        var allowed = (await catalog.GetAllowedAsync(candidates.Select(c => c.ProductId).ToList(), filters, ct))
            .ToDictionary(p => p.ProductId);
        candidates = candidates.Where(c => allowed.ContainsKey(c.ProductId)).ToList();
        retrievalMs += clock.GetElapsedTime(retrievalStart).TotalMilliseconds;

        // 5. Re-rank only the shortlist, and only if the requested page can contain it.
        var explanations = new Dictionary<long, RerankedItem>();
        var usedRerank = false;
        var shortlistSize = Math.Min(settings.EffectiveShortlist, candidates.Count);
        var pageOffset = (input.Page - 1) * input.PageSize;
        if (input.UseLlm && settings.EnableReranking && shortlistSize >= 2 && pageOffset < shortlistSize)
        {
            var shortlist = candidates.Take(shortlistSize).ToList();
            var start = clock.GetTimestamp();
            try
            {
                var result = await reranker.RerankAsync(new RerankRequest(
                    input.QueryText, input.QueryImage, input.QueryImageMime, requirements,
                    shortlist.Select(c => allowed[c.ProductId]).ToList(), language), ct);

                var allowedIds = shortlist.Select(c => c.ProductId).ToHashSet();
                var ordered = result.Ordered.Where(i => allowedIds.Contains(i.ProductId)).DistinctBy(i => i.ProductId).ToList();
                if (ordered.Count > 0)
                {
                    foreach (var item in ordered) explanations[item.ProductId] = item;
                    var byId = shortlist.ToDictionary(c => c.ProductId);
                    var reordered = ordered.Select(i => byId[i.ProductId])
                        .Concat(shortlist.Where(c => !explanations.ContainsKey(c.ProductId)))
                        .ToList();
                    candidates = reordered.Concat(candidates.Skip(shortlistSize)).ToList();
                    usedRerank = true;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception)
            {
                warnings.Add(PipelineWarnings.RerankFailed);
            }

            llmMs += clock.GetElapsedTime(start).TotalMilliseconds;
        }

        // 6. Page + response.
        var page = candidates.Skip(pageOffset).Take(input.PageSize).ToList();
        var publicIds = await images.GetPublicIdsAsync(page.Select(c => c.BestImageId).Distinct().ToList(), ct);

        var products = page.Select((c, i) =>
        {
            var p = allowed[c.ProductId];
            explanations.TryGetValue(c.ProductId, out var why);
            return new RecommendedProductDto(
                Rank: pageOffset + i + 1,
                ProductId: p.ProductId,
                Title: p.Title,
                Brand: p.Brand,
                Category: p.Category,
                Price: p.Price,
                Currency: p.Currency,
                InStock: p.InStock,
                RelevanceScore: Math.Round(c.Relevance, 4),
                ImageUrl: publicIds.TryGetValue(c.BestImageId, out var publicId)
                    ? $"/api/products/{p.ProductId}/images/{publicId}" : null,
                Explanation: why?.Explanation is { Length: > 0 } e ? e : null,
                ConfirmedMatches: why?.ConfirmedMatches ?? [],
                UnverifiedAttributes: why?.UnverifiedAttributes ?? []);
        }).ToList();

        var timings = new RecommendationTimingsDto(
            (int)embeddingMs, (int)retrievalMs, (int)llmMs, (int)clock.GetElapsedTime(totalStart).TotalMilliseconds);

        return new PipelineResult(mode, requirements, filters, products, candidates.Count, warnings, usedRerank, timings);
    }

    private async Task<float[]> EmbedTextAsync(string text, CancellationToken ct)
    {
        var result = await embeddings.EmbedTextQueryAsync(text, ct);
        return VectorMath.Normalize(EmbeddingValidator.Validate([result], indexing)[0].Result.Vector.Span);
    }

    private async Task<float[]> EmbedImageAsync(byte[] image, string mime, CancellationToken ct)
    {
        using var stream = new MemoryStream(image, writable: false);
        var results = await embeddings.EmbedImageAsync(stream, mime, ct);
        return VectorMath.Normalize(EmbeddingValidator.Validate(results, indexing)[0].Result.Vector.Span);
    }

    private async Task<IReadOnlyList<(long ProductId, float Score, long ImageId)>> SearchAsync(float[] query, CancellationToken ct)
    {
        var hits = await vectors.SearchAsync(query, indexing.ModelId, indexing.ModelVersion, settings.RetrievalCandidates, ct);
        return hits
            .Where(h => settings.MinSimilarity is not { } floor || h.Score >= floor)
            .GroupBy(h => h.ProductId)
            .Select(g => g.OrderByDescending(h => h.Score).ThenBy(h => h.ProductImageId).First())
            .OrderByDescending(h => h.Score).ThenBy(h => h.ProductId)
            .Select(h => (h.ProductId, h.Score, h.ProductImageId))
            .ToList();
    }

    private List<Candidate> Combine(
        IReadOnlyList<(long ProductId, float Score, long ImageId)>? text,
        IReadOnlyList<(long ProductId, float Score, long ImageId)>? image)
    {
        if (text is not null && image is not null)
        {
            var fused = ReciprocalRankFusion.Fuse([text.Select(h => h.ProductId).ToList(), image.Select(h => h.ProductId).ToList()], settings.RrfK);
            var imageById = image.ToDictionary(h => h.ProductId);
            var textById = text.ToDictionary(h => h.ProductId);
            var maxPossible = 2.0 / (settings.RrfK + 1);
            return fused.Select(f => new Candidate(
                f.Id, f.Score, Math.Clamp(f.Score / maxPossible, 0, 1),
                imageById.TryGetValue(f.Id, out var i) ? i.ImageId : textById[f.Id].ImageId)).ToList();
        }

        var single = text ?? image ?? [];
        return single.Select(h => new Candidate(h.ProductId, h.Score, Math.Clamp(h.Score, 0, 1), h.ImageId)).ToList();
    }
}
