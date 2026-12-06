namespace FileAnalysisService.Configuration;

public sealed class AnalysisOptions
{
    public const string SectionName = "Analysis";

    /// <summary>Каталог для базы отчётов (в Docker — volume /data).</summary>
    public string DataDirectory { get; set; } = "data";

    /// <summary>Адрес File Storing Service, откуда забираем файлы на проверку.</summary>
    public string FileStoringUrl { get; set; } = "http://localhost:5001/";

    public int FileStoringTimeoutSeconds { get; set; } = 15;

    public string DatabasePath => Path.Combine(DataDirectory, "reports.db");
}
