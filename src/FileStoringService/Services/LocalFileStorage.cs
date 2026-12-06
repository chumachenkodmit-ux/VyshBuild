using System.Security.Cryptography;
using FileStoringService.Configuration;
using FileStoringService.Data;
using FileStoringService.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FileStoringService.Services;

/// <summary>
/// Хранит файлы в локальном каталоге (docker volume), метаданные — в SQLite.
/// </summary>
public sealed class LocalFileStorage : IFileStorage
{
    private const int BufferSize = 81920;

    private readonly StorageDbContext _db;
    private readonly StorageOptions _options;
    private readonly ILogger<LocalFileStorage> _logger;

    public LocalFileStorage(StorageDbContext db, IOptions<StorageOptions> options, ILogger<LocalFileStorage> logger)
    {
        _db = db;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<StoredFile> Save(NewFile file, Stream content, CancellationToken ct)
    {
        Directory.CreateDirectory(_options.FilesDirectory);

        var id = Guid.NewGuid();
        var relativePath = $"{id:N}.bin";
        var fullPath = Path.Combine(_options.FilesDirectory, relativePath);

        try
        {
            long size = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var target = new FileStream(
                             fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, useAsync: true))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await content.ReadAsync(buffer.AsMemory(), ct)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    size += read;
                }
            }

            var stored = new StoredFile
            {
                Id = id,
                StudentName = file.StudentName,
                AssignmentId = file.AssignmentId,
                OriginalFileName = file.FileName,
                ContentType = file.ContentType,
                SizeBytes = size,
                Sha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant(),
                StoragePath = relativePath,
                UploadedAtUtc = DateTime.UtcNow,
            };

            _db.Files.Add(stored);
            await _db.SaveChangesAsync(ct);

            _logger.LogInformation(
                "Сохранён файл {FileId} ({FileName}, {Size} байт) от {Student} по заданию {Assignment}",
                stored.Id, stored.OriginalFileName, stored.SizeBytes, stored.StudentName, stored.AssignmentId);

            return stored;
        }
        catch
        {
            // Файл без записи в базе никому не нужен — убираем, чтобы не копить мусор.
            TryDelete(fullPath);
            throw;
        }
    }

    public Task<StoredFile?> Find(Guid id, CancellationToken ct) =>
        _db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, ct);

    public async Task<IReadOnlyList<StoredFile>> List(string? assignmentId, CancellationToken ct)
    {
        var query = _db.Files.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(assignmentId))
        {
            var normalized = assignmentId.Trim();
            query = query.Where(f => f.AssignmentId == normalized);
        }

        return await query.OrderBy(f => f.UploadedAtUtc).ToListAsync(ct);
    }

    public Stream? OpenContent(StoredFile file)
    {
        var fullPath = Path.Combine(_options.FilesDirectory, file.StoragePath);
        if (!File.Exists(fullPath))
        {
            _logger.LogError("Файл {FileId} есть в базе, но отсутствует на диске: {Path}", file.Id, fullPath);
            return null;
        }

        return new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize, useAsync: true);
    }

    private void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException ex)
        {
            _logger.LogWarning(ex, "Не удалось удалить частично записанный файл {Path}", path);
        }
    }
}
