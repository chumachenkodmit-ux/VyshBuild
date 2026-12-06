using System.IO.Compression;
using System.Text;

namespace FileAnalysisService.Analysis;

public interface IBuildAnalyzer
{
    AnalysisResult Analyze(string fileName, byte[] content);
}

/// <summary>
/// Эвристическая «проверка на собираемость». Реальной компиляции нет —
/// проверяется то, без чего проект точно не соберётся. Порядок проверок описан в README.
/// </summary>
public sealed class BuildAnalyzer : IBuildAnalyzer
{
    private const long MaxTextFileBytes = 1L * 1024 * 1024;
    private const long MaxTotalUncompressedBytes = 200L * 1024 * 1024;
    private const int MaxEntries = 5000;
    private const int MaxIssuesInMessage = 5;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private static readonly HashSet<string> TextExtensions = new(
        LanguageProfiles.All
            .SelectMany(p => p.SourceExtensions.Concat(p.ManifestExtensions))
            .Concat(new[] { ".md", ".txt", ".json", ".toml", ".xml", ".gradle", ".kts", ".sln", ".cfg", ".yml", ".yaml" }),
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> TextFileNames = new(
        LanguageProfiles.All.SelectMany(p => p.ManifestFileNames),
        StringComparer.OrdinalIgnoreCase);

    public AnalysisResult Analyze(string fileName, byte[] content)
    {
        var checks = new List<CheckResult>();

        // 1. Файл не пустой.
        if (content.Length == 0)
        {
            checks.Add(CheckResult.Fail(CheckNames.NotEmpty, "Файл пустой (0 байт) — собирать нечего."));
            return Finish(checks, "не определён", 0);
        }

        checks.Add(CheckResult.Pass(CheckNames.NotEmpty, $"Размер файла: {FormatSize(content.Length)}."));

        // 2. Формат: zip-архив или одиночный текстовый исходник.
        var isArchive = FileSignatures.IsZip(content);
        var files = isArchive ? ReadZip(content, checks) : ReadSingleFile(fileName, content, checks);
        if (files is null)
        {
            return Finish(checks, "не определён", 0);
        }

        var junk = files.Where(JunkDetector.IsJunk).ToList();
        var meaningful = files.Where(f => !JunkDetector.IsJunk(f)).ToList();

        // 3. Есть исходники поддерживаемого языка, определяем тип проекта.
        var profile = LanguageProfiles.Detect(meaningful);
        if (profile is null)
        {
            checks.Add(CheckResult.Fail(CheckNames.Sources, DescribeMissingSources(meaningful)));
            if (isArchive)
            {
                CheckJunk(junk, checks);
            }

            return Finish(checks, "не определён", 0);
        }

        var sources = meaningful.Where(profile.IsSource).ToList();
        checks.Add(CheckResult.Pass(
            CheckNames.Sources,
            $"Тип проекта: {profile.Name}; файлов исходников: {sources.Count}."));

        // 4–7. Файл сборки, точка входа, синтаксис, кодировка.
        CheckManifest(profile, meaningful, checks);
        CheckEntryPoint(profile, meaningful, checks);
        CheckBrackets(profile, sources, checks);
        CheckEncoding(sources, checks);

        // 8–9. Гигиена архива.
        if (isArchive)
        {
            CheckReadme(meaningful, checks);
            CheckJunk(junk, checks);
        }

        return Finish(checks, profile.Name, sources.Count);
    }

    private static List<SourceFile>? ReadSingleFile(string fileName, byte[] content, List<CheckResult> checks)
    {
        var unsupported = FileSignatures.DetectUnsupportedArchive(content);
        if (unsupported is not null)
        {
            checks.Add(CheckResult.Fail(
                CheckNames.Format,
                $"Формат {unsupported} не поддерживается — упакуйте проект в .zip."));
            return null;
        }

        var text = FileSignatures.LooksBinary(content) ? null : Decode(content);
        if (text is null)
        {
            checks.Add(CheckResult.Fail(
                CheckNames.Format,
                "Файл не является ни zip-архивом, ни текстовым исходником (похоже на бинарный файл)."));
            return null;
        }

        checks.Add(CheckResult.Pass(CheckNames.Format, "Одиночный текстовый файл (не архив)."));
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        return new List<SourceFile> { new(string.IsNullOrWhiteSpace(name) ? "source.txt" : name, content.Length, text) };
    }

    private static List<SourceFile>? ReadZip(byte[] content, List<CheckResult> checks)
    {
        var files = new List<SourceFile>();
        var unsafePaths = new List<string>();
        long totalSize = 0;

        try
        {
            using var archive = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
            if (archive.Entries.Count > MaxEntries)
            {
                checks.Add(CheckResult.Fail(
                    CheckNames.Format,
                    $"В архиве {archive.Entries.Count} записей — больше лимита {MaxEntries}. Похоже, внутри зависимости или артефакты сборки."));
                return null;
            }

            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name))
                {
                    continue; // каталог
                }

                var path = entry.FullName.Replace('\\', '/');
                if (IsUnsafePath(path))
                {
                    unsafePaths.Add(path);
                    continue;
                }

                totalSize += entry.Length;
                if (totalSize > MaxTotalUncompressedBytes)
                {
                    checks.Add(CheckResult.Fail(
                        CheckNames.Format,
                        $"Распакованный размер архива превышает {FormatSize(MaxTotalUncompressedBytes)} — подозрение на zip-бомбу."));
                    return null;
                }

                string? text = null;
                if (IsTextCandidate(path) && entry.Length <= MaxTextFileBytes)
                {
                    using var stream = entry.Open();
                    var bytes = ReadLimited(stream, MaxTextFileBytes);
                    text = bytes is null ? null : Decode(bytes);
                }

                files.Add(new SourceFile(path, entry.Length, text));
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
        {
            checks.Add(CheckResult.Fail(CheckNames.Format, $"Zip-архив повреждён или не читается: {ex.Message}"));
            return null;
        }

        if (unsafePaths.Count > 0)
        {
            checks.Add(CheckResult.Fail(
                CheckNames.Format,
                $"В архиве небезопасные пути (абсолютные или с ..): {string.Join(", ", unsafePaths.Take(MaxIssuesInMessage))}."));
            return null;
        }

        checks.Add(CheckResult.Pass(
            CheckNames.Format,
            $"Zip-архив открыт: файлов — {files.Count}, распакованный размер — {FormatSize(totalSize)}."));
        return files;
    }

    private static string DescribeMissingSources(IReadOnlyList<SourceFile> files)
    {
        if (files.Count == 0)
        {
            return "Архив пуст (или в нём только мусор вроде bin/obj/.DS_Store) — исходников нет.";
        }

        var onlyDocs = files.All(f => f.Extension is ".md" or ".txt" or ".pdf" or ".docx" or ".rst" or "");
        if (onlyDocs)
        {
            return $"В сдаче только документация ({string.Join(", ", files.Take(MaxIssuesInMessage).Select(f => f.RelativePath))}) — исходников нет.";
        }

        var supported = string.Join(", ", LanguageProfiles.All.Select(p => p.Name));
        return $"Не найдено исходников поддерживаемых языков ({supported}). " +
               $"Найдено: {string.Join(", ", files.Take(MaxIssuesInMessage).Select(f => f.RelativePath))}" +
               (files.Count > MaxIssuesInMessage ? $" и ещё {files.Count - MaxIssuesInMessage}." : ".");
    }

    private static void CheckManifest(LanguageProfile profile, IReadOnlyList<SourceFile> files, List<CheckResult> checks)
    {
        var manifests = files.Where(profile.IsManifest).ToList();
        if (manifests.Count == 0)
        {
            checks.Add(profile.MissingManifest switch
            {
                MissingManifestPolicy.Fail => CheckResult.Fail(
                    CheckNames.Manifest,
                    $"Не найден файл проекта ({profile.ManifestHint}) — собрать проект нечем."),
                MissingManifestPolicy.Warn => CheckResult.Warn(
                    CheckNames.Manifest,
                    $"Нет файла сборки ({profile.ManifestHint}); проверяем как набор исходников."),
                _ => CheckResult.Pass(
                    CheckNames.Manifest,
                    $"Файл зависимостей ({profile.ManifestHint}) не найден — для {profile.Name} это допустимо."),
            });
            return;
        }

        var problems = manifests
            .Select(ManifestValidator.Validate)
            .Where(problem => problem is not null)
            .Select(problem => problem!)
            .ToList();

        checks.Add(problems.Count == 0
            ? CheckResult.Pass(
                CheckNames.Manifest,
                $"Файл(ы) сборки на месте и корректны: {string.Join(", ", manifests.Take(MaxIssuesInMessage).Select(m => m.RelativePath))}.")
            : CheckResult.Fail(
                CheckNames.Manifest,
                $"Файл сборки повреждён: {string.Join("; ", problems.Take(MaxIssuesInMessage))}."));
    }

    private static void CheckEntryPoint(LanguageProfile profile, IReadOnlyList<SourceFile> files, List<CheckResult> checks)
    {
        var entryPoint = profile.FindEntryPoint(files);
        if (entryPoint is not null)
        {
            checks.Add(CheckResult.Pass(CheckNames.EntryPoint, $"Точка входа: {entryPoint}."));
        }
        else if (profile.LooksLikeLibrary?.Invoke(files) == true)
        {
            checks.Add(CheckResult.Warn(
                CheckNames.EntryPoint,
                "Точка входа не найдена, но проект похож на библиотеку — собраться может, запуститься — нет."));
        }
        else if (!profile.EntryPointRequired)
        {
            checks.Add(CheckResult.Warn(
                CheckNames.EntryPoint,
                $"Явная точка входа не найдена (ожидалось: {profile.EntryPointHint})."));
        }
        else
        {
            checks.Add(CheckResult.Fail(
                CheckNames.EntryPoint,
                $"Не найдена точка входа (ожидалось: {profile.EntryPointHint})."));
        }
    }

    private static void CheckBrackets(LanguageProfile profile, IReadOnlyList<SourceFile> sources, List<CheckResult> checks)
    {
        if (profile.Lexer is null)
        {
            return;
        }

        var issues = new List<string>();
        var checkedFiles = 0;
        foreach (var file in sources)
        {
            if (file.Text is null || profile.BracketCheckExcluded.Contains(file.Extension))
            {
                continue;
            }

            checkedFiles++;
            var issue = BracketBalanceChecker.Check(file.Text, profile.Lexer);
            if (issue is not null)
            {
                issues.Add($"{file.RelativePath}:{issue.Line}: {issue.Message}");
            }
        }

        if (checkedFiles == 0)
        {
            checks.Add(CheckResult.Warn(CheckNames.Syntax, "Ни один исходник не удалось проверить на баланс скобок."));
            return;
        }

        checks.Add(issues.Count == 0
            ? CheckResult.Pass(
                CheckNames.Syntax,
                $"Скобки, строки и комментарии сбалансированы (проверено файлов: {checkedFiles}).")
            : CheckResult.Fail(
                CheckNames.Syntax,
                $"Синтаксические ошибки: {string.Join("; ", issues.Take(MaxIssuesInMessage))}" +
                (issues.Count > MaxIssuesInMessage ? $" и ещё {issues.Count - MaxIssuesInMessage}." : ".")));
    }

    private static void CheckEncoding(IReadOnlyList<SourceFile> sources, List<CheckResult> checks)
    {
        var unreadable = sources.Where(f => f.Text is null).Select(f => f.RelativePath).ToList();
        var notUtf8 = sources
            .Where(f => f.Text is not null && f.Text.Contains('�'))
            .Select(f => f.RelativePath)
            .ToList();

        if (unreadable.Count == 0 && notUtf8.Count == 0)
        {
            checks.Add(CheckResult.Pass(CheckNames.Encoding, "Все исходники — текст в UTF-8."));
            return;
        }

        var parts = new List<string>();
        if (notUtf8.Count > 0)
        {
            parts.Add($"не в UTF-8: {string.Join(", ", notUtf8.Take(MaxIssuesInMessage))}");
        }

        if (unreadable.Count > 0)
        {
            parts.Add($"не проверены (бинарные или больше {FormatSize(MaxTextFileBytes)}): {string.Join(", ", unreadable.Take(MaxIssuesInMessage))}");
        }

        checks.Add(CheckResult.Warn(CheckNames.Encoding, $"Проблемы с исходниками — {string.Join("; ", parts)}."));
    }

    private static void CheckReadme(IReadOnlyList<SourceFile> files, List<CheckResult> checks)
    {
        var readme = files.FirstOrDefault(f => f.FileName.StartsWith("readme", StringComparison.OrdinalIgnoreCase));
        checks.Add(readme is not null
            ? CheckResult.Pass(CheckNames.Readme, $"README найден: {readme.RelativePath}.")
            : CheckResult.Warn(CheckNames.Readme, "В архиве нет README — проверяющему придётся угадывать, как запускать."));
    }

    private static void CheckJunk(IReadOnlyList<SourceFile> junk, List<CheckResult> checks)
    {
        if (junk.Count == 0)
        {
            checks.Add(CheckResult.Pass(CheckNames.Junk, "Лишних артефактов (bin/obj, node_modules, .idea, .DS_Store...) нет."));
            return;
        }

        var examples = JunkDetector.Describe(junk, MaxIssuesInMessage);
        checks.Add(CheckResult.Warn(
            CheckNames.Junk,
            $"В архиве лишние артефакты сборки/IDE ({junk.Count} файлов): {string.Join(", ", examples)}."));
    }

    private static AnalysisResult Finish(List<CheckResult> checks, string projectType, int sourceCount)
    {
        var failed = checks.Where(c => c.Status == CheckStatus.Failed).ToList();
        var warnings = checks.Count(c => c.Status == CheckStatus.Warning);

        var status = failed.Count > 0
            ? BuildStatus.Failed
            : warnings > 0 ? BuildStatus.PassedWithWarnings : BuildStatus.Passed;

        var summary = status switch
        {
            BuildStatus.Passed => $"Зелёный билд: {projectType}, исходников — {sourceCount}, все проверки пройдены.",
            BuildStatus.PassedWithWarnings => $"Зелёный билд с предупреждениями ({warnings}): {projectType}, исходников — {sourceCount}.",
            _ => $"Красный билд: {failed[0].Message}" +
                 (failed.Count > 1 ? $" (и ещё ошибок: {failed.Count - 1})" : string.Empty),
        };

        return new AnalysisResult(status, projectType, sourceCount, summary, checks);
    }

    private static bool IsTextCandidate(string path)
    {
        var fileName = Path.GetFileName(path);
        return TextFileNames.Contains(fileName) || TextExtensions.Contains(Path.GetExtension(path));
    }

    private static bool IsUnsafePath(string path) =>
        path.StartsWith('/') || path.Contains(':') || path.Split('/').Any(segment => segment == "..");

    private static byte[]? ReadLimited(Stream stream, long maxBytes)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static string? Decode(byte[] bytes)
    {
        if (Array.IndexOf(bytes, (byte)0) >= 0)
        {
            return null;
        }

        var text = Utf8.GetString(bytes);
        return text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} Б",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} КБ",
        _ => $"{bytes / (1024.0 * 1024):0.#} МБ",
    };
}
