namespace FileAnalysisService.Clients;

/// <summary>
/// Зависимый сервис недоступен или ответил ошибкой. StatusCode — то, что мы вернём своему клиенту.
/// </summary>
public sealed class DependencyException : Exception
{
    public DependencyException(string service, int statusCode, string errorCode, string message, Exception? inner = null)
        : base(message, inner)
    {
        Service = service;
        StatusCode = statusCode;
        ErrorCode = errorCode;
    }

    public string Service { get; }

    public int StatusCode { get; }

    public string ErrorCode { get; }
}

/// <summary>Сдача с таким идентификатором не найдена в хранилище.</summary>
public sealed class SubmissionNotFoundException : Exception
{
    public SubmissionNotFoundException(Guid submissionId)
        : base($"Сдача {submissionId} не найдена в хранилище файлов.")
    {
        SubmissionId = submissionId;
    }

    public Guid SubmissionId { get; }
}
