using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace FileAnalysisService.Analysis;

/// <summary>
/// Проверяет, что файл сборки хотя бы синтаксически корректен:
/// csproj/pom.xml — валидный XML с правильным корнем, package.json — валидный JSON и т.д.
/// </summary>
public static class ManifestValidator
{
    /// <summary>Возвращает описание проблемы или null, если файл выглядит корректно.</summary>
    public static string? Validate(SourceFile manifest)
    {
        if (manifest.Text is null)
        {
            return $"{manifest.RelativePath}: не читается как текст";
        }

        if (string.IsNullOrWhiteSpace(manifest.Text))
        {
            return $"{manifest.RelativePath}: файл пустой";
        }

        var name = manifest.FileName.ToLowerInvariant();
        return (manifest.Extension, name) switch
        {
            (".csproj", _) => ValidateXml(manifest, expectedRoot: "Project"),
            (_, "pom.xml") => ValidateXml(manifest, expectedRoot: "project"),
            (_, "package.json") => ValidateJsonObject(manifest),
            (_, "go.mod") => manifest.Text.Split('\n').Any(l => l.TrimStart().StartsWith("module ", StringComparison.Ordinal))
                ? null
                : $"{manifest.RelativePath}: нет директивы module",
            (_, "cargo.toml") => manifest.Text.Contains("[package]", StringComparison.Ordinal)
                                 || manifest.Text.Contains("[workspace]", StringComparison.Ordinal)
                ? null
                : $"{manifest.RelativePath}: нет секции [package]",
            _ => null,
        };
    }

    private static string? ValidateXml(SourceFile manifest, string expectedRoot)
    {
        try
        {
            var document = XDocument.Parse(manifest.Text!);
            var root = document.Root?.Name.LocalName;
            return string.Equals(root, expectedRoot, StringComparison.Ordinal)
                ? null
                : $"{manifest.RelativePath}: корневой элемент <{root}>, ожидался <{expectedRoot}>";
        }
        catch (XmlException ex)
        {
            return $"{manifest.RelativePath}: некорректный XML (строка {ex.LineNumber}: {ex.Message})";
        }
    }

    private static string? ValidateJsonObject(SourceFile manifest)
    {
        try
        {
            using var document = JsonDocument.Parse(manifest.Text!);
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? null
                : $"{manifest.RelativePath}: ожидался JSON-объект";
        }
        catch (JsonException ex)
        {
            return $"{manifest.RelativePath}: некорректный JSON ({ex.Message})";
        }
    }
}
