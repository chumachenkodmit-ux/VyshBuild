namespace FileAnalysisService.Analysis;

/// <summary>Результат отдельной проверки.</summary>
public enum CheckStatus
{
    Passed,
    Warning,
    Failed,
}

/// <summary>Итог «сборки».</summary>
public enum BuildStatus
{
    /// <summary>Все проверки пройдены — зелёный билд.</summary>
    Passed,

    /// <summary>Ошибок нет, но есть предупреждения — тоже зелёный билд.</summary>
    PassedWithWarnings,

    /// <summary>Хотя бы одна проверка провалена — красный билд.</summary>
    Failed,
}

/// <summary>Одна строчка отчёта: что проверяли и что получилось.</summary>
public sealed record CheckResult(string Name, CheckStatus Status, string Message)
{
    public static CheckResult Pass(string name, string message) => new(name, CheckStatus.Passed, message);

    public static CheckResult Warn(string name, string message) => new(name, CheckStatus.Warning, message);

    public static CheckResult Fail(string name, string message) => new(name, CheckStatus.Failed, message);
}

/// <summary>Результат анализа одной сдачи.</summary>
public sealed record AnalysisResult(
    BuildStatus Status,
    string ProjectType,
    int SourceFileCount,
    string Summary,
    IReadOnlyList<CheckResult> Checks)
{
    public bool Success => Status != BuildStatus.Failed;
}

/// <summary>Файл из сдачи: путь внутри архива, размер и (для текстовых файлов) содержимое.</summary>
public sealed record SourceFile(string RelativePath, long SizeBytes, string? Text)
{
    public string FileName => Path.GetFileName(RelativePath);

    public string Extension => Path.GetExtension(RelativePath).ToLowerInvariant();
}

/// <summary>Имена проверок — стабильные идентификаторы для клиентов.</summary>
public static class CheckNames
{
    public const string NotEmpty = "file_not_empty";
    public const string Format = "file_format";
    public const string Sources = "sources_present";
    public const string Manifest = "build_manifest";
    public const string EntryPoint = "entry_point";
    public const string Syntax = "syntax_brackets";
    public const string Encoding = "encoding";
    public const string Readme = "readme";
    public const string Junk = "no_build_junk";
}
