namespace FileStoringService.Configuration;

/// <summary>
/// Настройки хранилища: где лежат файлы и база метаданных.
/// </summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Корневой каталог данных сервиса (в Docker — volume /data).</summary>
    public string DataDirectory { get; set; } = "data";

    public string FilesDirectory => Path.Combine(DataDirectory, "files");

    public string DatabasePath => Path.Combine(DataDirectory, "storage.db");
}
