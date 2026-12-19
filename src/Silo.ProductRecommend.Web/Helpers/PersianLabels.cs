using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Web.Helpers;

/// <summary>All Persian display text for enums lives here, so pages stay free of switch statements.</summary>
public static class PersianLabels
{
    public static string JobStatus(IndexingJobStatus status) => status switch
    {
        IndexingJobStatus.Pending => "در انتظار",
        IndexingJobStatus.Processing => "در حال پردازش",
        IndexingJobStatus.Completed => "تکمیل‌شده",
        IndexingJobStatus.Failed => "ناموفق",
        _ => status.ToString()
    };

    public static string JobType(IndexingJobType type) => type switch
    {
        IndexingJobType.Initial => "ایندکس اولیه",
        IndexingJobType.Reindex => "ایندکس مجدد",
        _ => type.ToString()
    };

    public static string Mode(string mode) => mode switch
    {
        nameof(RecommendationMode.TextOnly) => "متن",
        nameof(RecommendationMode.ImageOnly) => "تصویر",
        nameof(RecommendationMode.TextAndImage) => "متن و تصویر",
        _ => mode
    };

    /// <summary>Customer-facing explanation of a degraded (but still successful) result.</summary>
    public static string Warning(string code) => code switch
    {
        "requirements_extraction_failed" => "تحلیل هوشمند درخواست انجام نشد؛ نتایج فقط بر اساس شباهت نمایش داده شده‌اند.",
        "rerank_failed" => "مرتب‌سازی هوشمند انجام نشد؛ نتایج بر اساس شباهت مرتب شده‌اند.",
        _ => code
    };
}
