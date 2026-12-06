using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using FileStoringService.Entities;

namespace FileStoringService.Contracts;

/// <summary>Запрос на сохранение файла (multipart/form-data).</summary>
public sealed class UploadFileRequest
{
    /// <summary>Кто сдаёт работу.</summary>
    [Required]
    [StringLength(200)]
    public string StudentName { get; set; } = string.Empty;

    /// <summary>Идентификатор задания, например hw3.</summary>
    [Required]
    [StringLength(100)]
    public string AssignmentId { get; set; } = string.Empty;

    /// <summary>Сам файл.</summary>
    [Required]
    public IFormFile File { get; set; } = null!;
}

/// <summary>Метаданные сохранённого файла.</summary>
public sealed record FileMetadataDto(
    Guid Id,
    string StudentName,
    string AssignmentId,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    DateTime UploadedAt)
{
    public static FileMetadataDto From(StoredFile file) => new(
        file.Id,
        file.StudentName,
        file.AssignmentId,
        file.OriginalFileName,
        file.ContentType,
        file.SizeBytes,
        file.Sha256,
        DateTime.SpecifyKind(file.UploadedAtUtc, DateTimeKind.Utc));
}

/// <summary>Единый формат ошибки сервиса.</summary>
public sealed record ErrorResponse(
    string Error,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Service = null);
