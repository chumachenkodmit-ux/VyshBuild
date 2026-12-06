using FileStoringService.Entities;

namespace FileStoringService.Services;

/// <summary>Метаданные нового файла, пришедшие вместе с загрузкой.</summary>
public sealed record NewFile(string StudentName, string AssignmentId, string FileName, string ContentType);

public interface IFileStorage
{
    /// <summary>Сохраняет содержимое на диск и регистрирует файл в базе.</summary>
    Task<StoredFile> Save(NewFile file, Stream content, CancellationToken ct);

    Task<StoredFile?> Find(Guid id, CancellationToken ct);

    Task<IReadOnlyList<StoredFile>> List(string? assignmentId, CancellationToken ct);

    /// <summary>Открывает содержимое файла на чтение или возвращает null, если файла на диске нет.</summary>
    Stream? OpenContent(StoredFile file);
}
