namespace FileStoringService.Configuration;

public static class UploadLimits
{
    /// <summary>Максимальный размер загружаемого файла — 50 МБ.</summary>
    public const long MaxFileBytes = 50L * 1024 * 1024;
}
