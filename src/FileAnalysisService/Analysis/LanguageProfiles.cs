using System.Text.Json;
using System.Text.RegularExpressions;

namespace FileAnalysisService.Analysis;

/// <summary>Что делать, если не найден файл сборки (csproj, pom.xml, CMakeLists.txt...).</summary>
public enum MissingManifestPolicy
{
    /// <summary>Без файла проекта собрать нельзя — красный билд.</summary>
    Fail,

    /// <summary>Можно собрать «руками» (javac, g++, go run) — предупреждение.</summary>
    Warn,

    /// <summary>Для языка это норма (скрипт на Python).</summary>
    Allow,
}

/// <summary>
/// Описание того, как выглядит «собираемый» проект на конкретном языке:
/// исходники, файлы сборки, точка входа и правила лексики для проверки скобок.
/// </summary>
public sealed class LanguageProfile
{
    private static readonly IReadOnlySet<string> EmptySet = new HashSet<string>();

    public required string Name { get; init; }

    public required IReadOnlySet<string> SourceExtensions { get; init; }

    public IReadOnlySet<string> ManifestFileNames { get; init; } = EmptySet;

    public IReadOnlySet<string> ManifestExtensions { get; init; } = EmptySet;

    /// <summary>Подсказка для отчёта, какой файл сборки ожидается.</summary>
    public required string ManifestHint { get; init; }

    public MissingManifestPolicy MissingManifest { get; init; } = MissingManifestPolicy.Warn;

    /// <summary>Подсказка для отчёта, какая точка входа ожидается.</summary>
    public required string EntryPointHint { get; init; }

    /// <summary>Если false — отсутствие точки входа даёт предупреждение, а не ошибку.</summary>
    public bool EntryPointRequired { get; init; } = true;

    /// <summary>Ищет точку входа и возвращает её описание или null.</summary>
    public required Func<IReadOnlyList<SourceFile>, string?> FindEntryPoint { get; init; }

    /// <summary>Похоже ли, что это библиотека (тогда точки входа может и не быть).</summary>
    public Func<IReadOnlyList<SourceFile>, bool>? LooksLikeLibrary { get; init; }

    /// <summary>Правила лексера для проверки скобок; null — проверка не выполняется.</summary>
    public LexerOptions? Lexer { get; init; }

    /// <summary>Расширения, которые не проверяются на скобки (например, JSX — в нём свободный текст).</summary>
    public IReadOnlySet<string> BracketCheckExcluded { get; init; } = EmptySet;

    public bool IsSource(SourceFile file) => SourceExtensions.Contains(file.Extension);

    public bool IsManifest(SourceFile file) =>
        ManifestFileNames.Contains(file.FileName) || ManifestExtensions.Contains(file.Extension);
}

/// <summary>Поддерживаемые языки и выбор подходящего профиля для сдачи.</summary>
public static class LanguageProfiles
{
    private static readonly Regex CSharpMain = new(@"\bstatic\b[^;{}()]*\bMain\s*\(", RegexOptions.Compiled);

    private static readonly Regex CSharpExecutableProject = new(
        @"<OutputType>\s*(Exe|WinExe)\s*</OutputType>|Sdk\s*=\s*""Microsoft\.NET\.Sdk\.(Web|Worker|Razor|BlazorWebAssembly)""",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex JavaMain = new(@"\bstatic\b[^;{}()]*\bvoid\s+main\s*\(", RegexOptions.Compiled);
    private static readonly Regex KotlinMain = new(@"\bfun\s+main\s*\(", RegexOptions.Compiled);
    private static readonly Regex CMain = new(@"\b(int|void|auto)\s+main\s*\(", RegexOptions.Compiled);
    private static readonly Regex GoMain = new(@"\bfunc\s+main\s*\(\s*\)", RegexOptions.Compiled);
    private static readonly Regex RustMain = new(@"\bfn\s+main\s*\(", RegexOptions.Compiled);
    private static readonly Regex PythonMainGuard = new(@"if\s+__name__\s*==\s*['""]__main__['""]", RegexOptions.Compiled);

    private static readonly IReadOnlySet<string> PythonEntryNames =
        Set("main.py", "__main__.py", "app.py", "manage.py", "run.py");

    private static readonly IReadOnlySet<string> NodeEntryNames = Set(
        "index.js", "index.ts", "main.js", "main.ts", "app.js", "app.ts", "server.js", "server.ts",
        "index.mjs", "main.mjs");

    public static readonly LanguageProfile CSharp = new()
    {
        Name = "C# (.NET)",
        SourceExtensions = Set(".cs"),
        ManifestExtensions = Set(".csproj"),
        ManifestHint = "*.csproj",
        MissingManifest = MissingManifestPolicy.Fail,
        EntryPointHint = "метод static Main или Program.cs с top-level statements",
        FindEntryPoint = files =>
        {
            var csFiles = files.Where(f => f.Extension == ".cs" && f.Text is not null).ToList();
            var withMain = csFiles.FirstOrDefault(f => CSharpMain.IsMatch(f.Text!));
            if (withMain is not null)
            {
                return $"{withMain.RelativePath} (метод Main)";
            }

            var program = csFiles.FirstOrDefault(f =>
                f.FileName.Equals("Program.cs", StringComparison.OrdinalIgnoreCase));
            return program is null ? null : $"{program.RelativePath} (top-level statements)";
        },
        LooksLikeLibrary = files =>
        {
            var projects = files.Where(f => f.Extension == ".csproj" && f.Text is not null).ToList();
            return projects.Count > 0 && projects.All(p => !CSharpExecutableProject.IsMatch(p.Text!));
        },
        Lexer = new LexerOptions { VerbatimStrings = true, TripleQuoteStrings = true },
    };

    public static readonly LanguageProfile Jvm = new()
    {
        Name = "Java / Kotlin (JVM)",
        SourceExtensions = Set(".java", ".kt"),
        ManifestFileNames = Set("pom.xml", "build.gradle", "build.gradle.kts"),
        ManifestHint = "pom.xml или build.gradle(.kts)",
        EntryPointHint = "public static void main(...) или fun main()",
        FindEntryPoint = files => FindByRegex(files, ".java", JavaMain, "метод main")
                                  ?? FindByRegex(files, ".kt", KotlinMain, "fun main"),
        Lexer = new LexerOptions { TripleQuoteStrings = true },
    };

    public static readonly LanguageProfile CFamily = new()
    {
        Name = "C / C++",
        SourceExtensions = Set(".c", ".h", ".cpp", ".cc", ".cxx", ".hpp", ".hh"),
        ManifestFileNames = Set("CMakeLists.txt", "Makefile", "makefile", "GNUmakefile", "meson.build"),
        ManifestHint = "CMakeLists.txt или Makefile",
        EntryPointHint = "функция main()",
        FindEntryPoint = files =>
            FindByRegex(files, new[] { ".c", ".cpp", ".cc", ".cxx" }, CMain, "функция main"),
        Lexer = new LexerOptions(),
    };

    public static readonly LanguageProfile Go = new()
    {
        Name = "Go",
        SourceExtensions = Set(".go"),
        ManifestFileNames = Set("go.mod"),
        ManifestHint = "go.mod",
        EntryPointHint = "func main()",
        FindEntryPoint = files => FindByRegex(files, ".go", GoMain, "func main"),
        Lexer = new LexerOptions { BacktickStrings = true, BacktickEscapes = false },
    };

    public static readonly LanguageProfile Rust = new()
    {
        Name = "Rust",
        SourceExtensions = Set(".rs"),
        ManifestFileNames = Set("Cargo.toml"),
        ManifestHint = "Cargo.toml",
        EntryPointHint = "fn main()",
        FindEntryPoint = files => FindByRegex(files, ".rs", RustMain, "fn main"),
        LooksLikeLibrary = files => files.Any(f => f.FileName.Equals("lib.rs", StringComparison.OrdinalIgnoreCase)),
        Lexer = new LexerOptions { MultilineStrings = true },
    };

    public static readonly LanguageProfile Node = new()
    {
        Name = "JavaScript / TypeScript (Node.js)",
        SourceExtensions = Set(".js", ".mjs", ".cjs", ".ts", ".jsx", ".tsx"),
        ManifestFileNames = Set("package.json"),
        ManifestHint = "package.json",
        EntryPointHint = "поле main / скрипт start в package.json или index.js/main.js/app.js",
        FindEntryPoint = files =>
        {
            var package = files.FirstOrDefault(f =>
                f.FileName.Equals("package.json", StringComparison.OrdinalIgnoreCase) && f.Text is not null);
            if (package is not null && PackageJsonDeclaresEntry(package.Text!))
            {
                return $"{package.RelativePath} (поле main или скрипт start)";
            }

            return files.FirstOrDefault(f => NodeEntryNames.Contains(f.FileName))?.RelativePath;
        },
        Lexer = new LexerOptions { SingleQuoteStrings = true, BacktickStrings = true, BacktickEscapes = true },
        BracketCheckExcluded = Set(".jsx", ".tsx"),
    };

    public static readonly LanguageProfile Python = new()
    {
        Name = "Python",
        SourceExtensions = Set(".py"),
        ManifestFileNames = Set("requirements.txt", "pyproject.toml", "setup.py", "setup.cfg", "Pipfile"),
        ManifestHint = "requirements.txt или pyproject.toml",
        MissingManifest = MissingManifestPolicy.Allow,
        EntryPointHint = "main.py / app.py или блок if __name__ == \"__main__\"",
        EntryPointRequired = false,
        FindEntryPoint = files =>
        {
            var pyFiles = files.Where(f => f.Extension == ".py").ToList();
            var named = pyFiles.FirstOrDefault(f => PythonEntryNames.Contains(f.FileName));
            if (named is not null)
            {
                return named.RelativePath;
            }

            var guarded = FindByRegex(pyFiles, ".py", PythonMainGuard, "if __name__ == \"__main__\"");
            if (guarded is not null)
            {
                return guarded;
            }

            return pyFiles.Count == 1 ? $"{pyFiles[0].RelativePath} (единственный модуль)" : null;
        },
        Lexer = new LexerOptions
        {
            CStyleComments = false,
            HashComments = true,
            SingleQuoteStrings = true,
            TripleQuoteStrings = true,
        },
    };

    /// <summary>
    /// Порядок важен: если в архиве есть файлы сборки нескольких языков
    /// (например, .NET-бэкенд и package.json фронтенда), побеждает тот, что выше.
    /// </summary>
    public static readonly IReadOnlyList<LanguageProfile> All = new[] { CSharp, Jvm, CFamily, Go, Rust, Node, Python };

    /// <summary>
    /// Определяет тип проекта: сначала по файлу сборки (среди языков, для которых есть исходники),
    /// иначе — по самому массовому языку исходников. null — исходников нет вообще.
    /// </summary>
    public static LanguageProfile? Detect(IReadOnlyList<SourceFile> files)
    {
        var candidates = All
            .Select(profile => new
            {
                Profile = profile,
                Sources = files.Count(profile.IsSource),
                HasManifest = files.Any(profile.IsManifest),
            })
            .Where(c => c.Sources > 0)
            .ToList();

        if (candidates.Count == 0)
        {
            return null;
        }

        var withManifest = candidates.FirstOrDefault(c => c.HasManifest);
        return withManifest is not null
            ? withManifest.Profile
            : candidates.OrderByDescending(c => c.Sources).First().Profile;
    }

    private static string? FindByRegex(IReadOnlyList<SourceFile> files, string extension, Regex regex, string label) =>
        FindByRegex(files, new[] { extension }, regex, label);

    private static string? FindByRegex(IReadOnlyList<SourceFile> files, string[] extensions, Regex regex, string label)
    {
        var match = files.FirstOrDefault(f =>
            extensions.Contains(f.Extension) && f.Text is not null && regex.IsMatch(f.Text));
        return match is null ? null : $"{match.RelativePath} ({label})";
    }

    private static bool PackageJsonDeclaresEntry(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (root.TryGetProperty("main", out var main) && main.ValueKind == JsonValueKind.String)
            {
                return true;
            }

            return root.TryGetProperty("scripts", out var scripts)
                   && scripts.ValueKind == JsonValueKind.Object
                   && (scripts.TryGetProperty("start", out _) || scripts.TryGetProperty("dev", out _));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static IReadOnlySet<string> Set(params string[] items) =>
        new HashSet<string>(items, StringComparer.OrdinalIgnoreCase);
}
