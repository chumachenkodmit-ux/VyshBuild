namespace FileAnalysisService.Analysis;

/// <summary>Особенности лексики языка, важные для поиска строк и комментариев.</summary>
public sealed record LexerOptions
{
    /// <summary>Комментарии // и /* */ (все C-подобные языки).</summary>
    public bool CStyleComments { get; init; } = true;

    /// <summary>Комментарии # до конца строки (Python).</summary>
    public bool HashComments { get; init; }

    /// <summary>'...' — строка произвольной длины (JS, Python), а не символьный литерал.</summary>
    public bool SingleQuoteStrings { get; init; }

    /// <summary>Многострочные строки из трёх кавычек (Python, Kotlin, Java text blocks, C# raw strings).</summary>
    public bool TripleQuoteStrings { get; init; }

    /// <summary>Строки в обратных кавычках (JS template literals, Go raw strings).</summary>
    public bool BacktickStrings { get; init; }

    /// <summary>Работает ли экранирование \ внутри строк в обратных кавычках (в JS — да, в Go — нет).</summary>
    public bool BacktickEscapes { get; init; }

    /// <summary>Verbatim-строки C# (@"...", "" внутри — экранированная кавычка).</summary>
    public bool VerbatimStrings { get; init; }

    /// <summary>Обычные строки могут содержать перевод строки (Rust).</summary>
    public bool MultilineStrings { get; init; }
}

/// <summary>Найденная синтаксическая проблема.</summary>
public sealed record SyntaxIssue(int Line, string Message);

/// <summary>
/// Упрощённый лексер: пропускает комментарии и строковые литералы и проверяет,
/// что круглые, квадратные и фигурные скобки сбалансированы и правильно вложены.
/// Это самая частая причина «не собирается» после неаккуратного копипаста или мерджа.
/// </summary>
public static class BracketBalanceChecker
{
    public static SyntaxIssue? Check(string text, LexerOptions options)
    {
        var stack = new Stack<(char Bracket, int Line)>();
        var line = 1;
        var i = 0;
        var length = text.Length;

        while (i < length)
        {
            var c = text[i];
            var next = i + 1 < length ? text[i + 1] : '\0';

            if (c == '\n')
            {
                line++;
                i++;
                continue;
            }

            // Однострочные комментарии.
            if ((options.CStyleComments && c == '/' && next == '/') || (options.HashComments && c == '#'))
            {
                i = SkipToLineEnd(text, i);
                continue;
            }

            // Многострочные комментарии.
            if (options.CStyleComments && c == '/' && next == '*')
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    return new SyntaxIssue(line, "незакрытый многострочный комментарий /* ... */");
                }

                line += CountNewLines(text, i, end + 2);
                i = end + 2;
                continue;
            }

            // Строки в двойных (а для некоторых языков — и в одинарных) кавычках.
            if (c == '"' || (c == '\'' && options.SingleQuoteStrings))
            {
                var startLine = line;
                var end = SkipString(text, i, c, options);
                if (end < 0)
                {
                    return new SyntaxIssue(startLine, "незакрытая строковая константа");
                }

                line += CountNewLines(text, i, end);
                i = end;
                continue;
            }

            // Символьные литералы вида 'x', '\n', 'A'. Всё остальное с апострофом
            // (лайфтаймы Rust 'a, разделители разрядов C++ 1'000) просто пропускаем.
            if (c == '\'')
            {
                var end = TrySkipCharLiteral(text, i);
                i = end > 0 ? end : i + 1;
                continue;
            }

            if (c == '`' && options.BacktickStrings)
            {
                var startLine = line;
                var end = SkipQuoted(text, i + 1, '`', allowNewLines: true, allowEscapes: options.BacktickEscapes);
                if (end < 0)
                {
                    return new SyntaxIssue(startLine, "незакрытая строка в обратных кавычках `...`");
                }

                line += CountNewLines(text, i, end);
                i = end;
                continue;
            }

            if (c is '(' or '[' or '{')
            {
                stack.Push((c, line));
            }
            else if (c is ')' or ']' or '}')
            {
                if (stack.Count == 0)
                {
                    return new SyntaxIssue(line, $"лишняя закрывающая скобка '{c}'");
                }

                var (open, openLine) = stack.Pop();
                if (!IsPair(open, c))
                {
                    return new SyntaxIssue(
                        line,
                        $"скобка '{c}' закрывает '{open}' из строки {openLine} — ожидалась '{ClosingFor(open)}'");
                }
            }

            i++;
        }

        if (stack.Count > 0)
        {
            var (open, openLine) = stack.Peek();
            return new SyntaxIssue(
                openLine,
                $"не закрыта скобка '{open}' (всего незакрытых: {stack.Count}) — ожидалась '{ClosingFor(open)}'");
        }

        return null;
    }

    private static int SkipString(string text, int start, char quote, LexerOptions options)
    {
        // """ ... """ (а также '''...''' в Python).
        if (options.TripleQuoteStrings
            && start + 2 < text.Length
            && text[start + 1] == quote
            && text[start + 2] == quote)
        {
            var delimiter = new string(quote, 3);
            var close = text.IndexOf(delimiter, start + 3, StringComparison.Ordinal);
            if (close < 0)
            {
                return -1;
            }

            // Raw-строки C# могут закрываться более чем тремя кавычками.
            var end = close + 3;
            while (end < text.Length && text[end] == quote)
            {
                end++;
            }

            return end;
        }

        if (quote == '"' && options.VerbatimStrings && IsVerbatimPrefix(text, start))
        {
            return SkipVerbatimString(text, start + 1);
        }

        return SkipQuoted(text, start + 1, quote, allowNewLines: options.MultilineStrings, allowEscapes: true);
    }

    private static int SkipQuoted(string text, int start, char quote, bool allowNewLines, bool allowEscapes)
    {
        for (var j = start; j < text.Length; j++)
        {
            var ch = text[j];
            if (allowEscapes && ch == '\\')
            {
                j++;
                continue;
            }

            if (ch == quote)
            {
                return j + 1;
            }

            if (ch == '\n' && !allowNewLines)
            {
                return -1;
            }
        }

        return -1;
    }

    private static bool IsVerbatimPrefix(string text, int quoteIndex)
    {
        // @"...", $@"...", @$"..."
        if (quoteIndex >= 1 && text[quoteIndex - 1] == '@')
        {
            return true;
        }

        return quoteIndex >= 2 && text[quoteIndex - 1] == '$' && text[quoteIndex - 2] == '@';
    }

    private static int SkipVerbatimString(string text, int start)
    {
        for (var j = start; j < text.Length; j++)
        {
            if (text[j] != '"')
            {
                continue;
            }

            if (j + 1 < text.Length && text[j + 1] == '"')
            {
                j++; // "" — экранированная кавычка
                continue;
            }

            return j + 1;
        }

        return -1;
    }

    private static int TrySkipCharLiteral(string text, int start)
    {
        if (start + 2 >= text.Length)
        {
            return -1;
        }

        if (text[start + 1] != '\\')
        {
            return text[start + 2] == '\'' ? start + 3 : -1;
        }

        // Экранированный символ: '\n', '\'', '\x41', 'A', '\u{1F600}'.
        var limit = Math.Min(text.Length, start + 12);
        for (var j = start + 3; j < limit; j++)
        {
            if (text[j] == '\'')
            {
                return j + 1;
            }

            if (text[j] == '\n')
            {
                return -1;
            }
        }

        return -1;
    }

    private static int SkipToLineEnd(string text, int start)
    {
        var end = text.IndexOf('\n', start);
        return end < 0 ? text.Length : end;
    }

    private static int CountNewLines(string text, int from, int to)
    {
        var count = 0;
        var upper = Math.Min(to, text.Length);
        for (var j = from; j < upper; j++)
        {
            if (text[j] == '\n')
            {
                count++;
            }
        }

        return count;
    }

    private static bool IsPair(char open, char close) =>
        (open == '(' && close == ')') || (open == '[' && close == ']') || (open == '{' && close == '}');

    private static char ClosingFor(char open) => open switch
    {
        '(' => ')',
        '[' => ']',
        _ => '}',
    };
}
