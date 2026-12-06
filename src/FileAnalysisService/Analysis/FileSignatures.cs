using System.Text;

namespace FileAnalysisService.Analysis;

/// <summary>Определение формата файла по сигнатуре (magic bytes), а не по расширению.</summary>
public static class FileSignatures
{
    private const int BinaryProbeLength = 8000;

    public static bool IsZip(byte[] data) =>
        data.Length >= 4
        && data[0] == 0x50 && data[1] == 0x4B
        && ((data[2] == 0x03 && data[3] == 0x04) || (data[2] == 0x05 && data[3] == 0x06));

    /// <summary>Распознаёт архивы, которые мы не распаковываем, чтобы дать внятную подсказку.</summary>
    public static string? DetectUnsupportedArchive(byte[] data)
    {
        if (StartsWith(data, 0x1F, 0x8B))
        {
            return "gzip (.gz / .tar.gz)";
        }

        if (StartsWith(data, 0x52, 0x61, 0x72, 0x21))
        {
            return "RAR";
        }

        if (StartsWith(data, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C))
        {
            return "7-Zip";
        }

        if (StartsWith(data, 0x42, 0x5A, 0x68))
        {
            return "bzip2";
        }

        if (data.Length > 262 && Encoding.ASCII.GetString(data, 257, 5) == "ustar")
        {
            return "tar";
        }

        return null;
    }

    /// <summary>Нулевой байт в начале файла — почти наверняка бинарный файл.</summary>
    public static bool LooksBinary(byte[] data)
    {
        var probe = Math.Min(data.Length, BinaryProbeLength);
        return Array.IndexOf(data, (byte)0, 0, probe) >= 0;
    }

    private static bool StartsWith(byte[] data, params byte[] signature) =>
        data.Length >= signature.Length && data.AsSpan(0, signature.Length).SequenceEqual(signature);
}
