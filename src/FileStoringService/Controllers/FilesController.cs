using FileStoringService.Configuration;
using FileStoringService.Contracts;
using FileStoringService.Services;
using Microsoft.AspNetCore.Mvc;

namespace FileStoringService.Controllers;

/// <summary>
/// Хранение и выдача файлов (артефактов сдач). Никакой бизнес-логики проверки здесь нет.
/// </summary>
[ApiController]
[Route("files")]
public sealed class FilesController : ControllerBase
{
    private const int MaxFileNameLength = 255;

    private readonly IFileStorage _storage;

    public FilesController(IFileStorage storage)
    {
        _storage = storage;
    }

    /// <summary>Сохранить файл вместе с метаданными сдачи.</summary>
    /// <response code="201">Файл сохранён.</response>
    /// <response code="400">Не переданы обязательные поля или файл.</response>
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(UploadLimits.MaxFileBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = UploadLimits.MaxFileBytes)]
    [ProducesResponseType(typeof(FileMetadataDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<FileMetadataDto>> Upload([FromForm] UploadFileRequest request, CancellationToken ct)
    {
        var fileName = SanitizeFileName(request.File.FileName);
        var contentType = string.IsNullOrWhiteSpace(request.File.ContentType)
            ? "application/octet-stream"
            : request.File.ContentType;

        await using var content = request.File.OpenReadStream();
        var stored = await _storage.Save(
            new NewFile(request.StudentName.Trim(), request.AssignmentId.Trim(), fileName, contentType),
            content,
            ct);

        return CreatedAtAction(nameof(GetMetadata), new { id = stored.Id }, FileMetadataDto.From(stored));
    }

    /// <summary>Список сохранённых файлов, опционально — только по одному заданию.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<FileMetadataDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<FileMetadataDto>>> List([FromQuery] string? assignmentId, CancellationToken ct)
    {
        var files = await _storage.List(assignmentId, ct);
        return Ok(files.Select(FileMetadataDto.From).ToList());
    }

    /// <summary>Метаданные файла.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(FileMetadataDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FileMetadataDto>> GetMetadata(Guid id, CancellationToken ct)
    {
        var stored = await _storage.Find(id, ct);
        return stored is null ? NotFound(FileNotFound(id)) : Ok(FileMetadataDto.From(stored));
    }

    /// <summary>Скачать содержимое файла.</summary>
    /// <response code="200">Содержимое файла.</response>
    /// <response code="404">Файл не найден.</response>
    /// <response code="410">Запись есть, но файл пропал с диска.</response>
    [HttpGet("{id:guid}/content")]
    [ProducesResponseType(typeof(FileResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status410Gone)]
    public async Task<IActionResult> GetContent(Guid id, CancellationToken ct)
    {
        var stored = await _storage.Find(id, ct);
        if (stored is null)
        {
            return NotFound(FileNotFound(id));
        }

        var stream = _storage.OpenContent(stored);
        if (stream is null)
        {
            return StatusCode(
                StatusCodes.Status410Gone,
                new ErrorResponse("file_content_missing", $"Содержимое файла {id} отсутствует в хранилище."));
        }

        return File(stream, stored.ContentType, stored.OriginalFileName);
    }

    private static ErrorResponse FileNotFound(Guid id) =>
        new("file_not_found", $"Сдача (файл) с идентификатором {id} не найдена.");

    private static string SanitizeFileName(string? rawName)
    {
        // Браузеры и клиенты иногда присылают полный путь — оставляем только имя.
        var name = Path.GetFileName((rawName ?? string.Empty).Replace('\\', '/')).Trim();
        if (string.IsNullOrEmpty(name))
        {
            name = "upload.bin";
        }

        return name.Length <= MaxFileNameLength ? name : name[^MaxFileNameLength..];
    }
}
