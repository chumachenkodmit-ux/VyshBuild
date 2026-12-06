namespace ApiGateway.Configuration;

/// <summary>Адреса и таймауты внутренних сервисов.</summary>
public sealed class GatewayOptions
{
    public const string SectionName = "Services";

    public string FileStoringUrl { get; set; } = "http://localhost:5001/";

    public string FileAnalysisUrl { get; set; } = "http://localhost:5002/";

    public int FileStoringTimeoutSeconds { get; set; } = 30;

    /// <summary>Анализ включает скачивание файла из хранилища, поэтому таймаут больше.</summary>
    public int FileAnalysisTimeoutSeconds { get; set; } = 60;
}

public static class UploadLimits
{
    /// <summary>Максимальный размер сдачи — 50 МБ.</summary>
    public const long MaxFileBytes = 50L * 1024 * 1024;
}
