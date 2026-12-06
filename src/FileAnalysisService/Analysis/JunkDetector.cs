namespace FileAnalysisService.Analysis;

/// <summary>
/// Распознаёт то, чему не место в сдаче исходников: результаты сборки, кэши IDE,
/// зависимости и системный мусор macOS/Windows.
/// </summary>
public static class JunkDetector
{
    private static readonly HashSet<string> JunkDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "node_modules", ".idea", ".vs", "__pycache__", "__MACOSX", ".git", ".gradle",
        "target", "cmake-build-debug", "cmake-build-release", ".venv", "venv", ".pytest_cache",
    };

    private static readonly HashSet<string> JunkFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".DS_Store", "Thumbs.db", "desktop.ini",
    };

    private static readonly HashSet<string> JunkExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".pdb", ".o", ".obj", ".class", ".pyc", ".so", ".dylib", ".a", ".lib",
    };

    public static bool IsJunk(SourceFile file)
    {
        var segments = file.RelativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < segments.Length - 1; i++)
        {
            if (JunkDirectories.Contains(segments[i]))
            {
                return true;
            }
        }

        return JunkFileNames.Contains(file.FileName) || JunkExtensions.Contains(file.Extension);
    }

    /// <summary>Короткое описание мусора для отчёта: каталоги верхнего уровня или имена файлов.</summary>
    public static IReadOnlyList<string> Describe(IEnumerable<SourceFile> junk, int limit)
    {
        return junk
            .Select(f =>
            {
                var segments = f.RelativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < segments.Length - 1; i++)
                {
                    if (JunkDirectories.Contains(segments[i]))
                    {
                        return string.Join('/', segments.Take(i + 1)) + "/";
                    }
                }

                return f.RelativePath;
            })
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(limit)
            .ToList();
    }
}
