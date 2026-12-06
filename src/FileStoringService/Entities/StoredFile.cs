namespace FileStoringService.Entities;

/// <summary>
/// Сохранённый артефакт сдачи: сам файл лежит на диске, здесь — его метаданные
/// (кто сдал, по какому заданию, когда, размер и хэш).
/// Идентификатор файла одновременно является идентификатором сдачи (submissionId).
/// </summary>
public sealed class StoredFile
{
    public Guid Id { get; set; }

    public string StudentName { get; set; } = string.Empty;

    public string AssignmentId { get; set; } = string.Empty;

    public string OriginalFileName { get; set; } = string.Empty;

    public string ContentType { get; set; } = "application/octet-stream";

    public long SizeBytes { get; set; }

    public string Sha256 { get; set; } = string.Empty;

    /// <summary>Путь к файлу относительно каталога файлов.</summary>
    public string StoragePath { get; set; } = string.Empty;

    public DateTime UploadedAtUtc { get; set; }
}
