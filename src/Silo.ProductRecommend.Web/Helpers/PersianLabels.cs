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
}
