// Код згенеровано за допомогою ШІ-асистента, перевірено та відредаговано вручну (включаючи коментарі).

using System.Globalization;

namespace waterfall.UI.Converters;

/// <summary>
/// Перетворює базовий Markdown відповіді ШІ (<c>### Заголовок</c>, <c>**жирний**</c>, <c>*курсив*</c>,
/// <c>`код`</c>, списки <c>- </c>/<c>* </c>) на нативний MAUI <see cref="FormattedString"/>.
/// Безпечно обробляє незавершені маркери під час інкрементального SSE-стрімінгу.
/// </summary>
public sealed class MarkdownFormattedStringConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        FormattedString formatted = new();
        string text = value as string ?? string.Empty;
        if (string.IsNullOrEmpty(text))
        {
            return formatted;
        }

        Color bodyColor = ResolveColor("White", "#F2EFEA");
        Color accentColor = ResolveColor("Primary", "#D4745E");

        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        string[] lines = normalized.Split('\n');

        bool emittedAnyLine = false;
        for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            string line = lines[lineIndex];
            string trimmedStart = line.TrimStart();

            if (IsMarkdownTableDivider(trimmedStart))
            {
                continue;
            }

            if (emittedAnyLine)
            {
                formatted.Spans.Add(new Span { Text = "\n" });
            }
            emittedAnyLine = true;

            if (TryParseTableRow(trimmedStart, out string flattenedRow))
            {
                AppendInlineSpans(formatted, flattenedRow, 13.5, bodyColor, forceBold: false, accentColor);
                continue;
            }

            if (TryParseHeading(trimmedStart, out int level, out string headingText))
            {
                double size = level <= 2 ? 15.5 : 14.5;
                AppendInlineSpans(formatted, headingText, size, accentColor, forceBold: true);
                continue;
            }

            if (trimmedStart.StartsWith("- ", StringComparison.Ordinal) ||
                trimmedStart.StartsWith("* ", StringComparison.Ordinal))
            {
                int indent = line.Length - trimmedStart.Length;
                string prefix = indent > 0 ? new string(' ', Math.Min(indent, 4)) + "• " : "• ";
                formatted.Spans.Add(new Span { Text = prefix, FontSize = 14, TextColor = accentColor, FontFamily = "OpenSansSemibold" });
                AppendInlineSpans(formatted, trimmedStart[2..], 14, bodyColor, forceBold: false, accentColor);
                continue;
            }

            AppendInlineSpans(formatted, line, 14, bodyColor, forceBold: false, accentColor);
        }

        return formatted;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static bool IsMarkdownTableDivider(string trimmed)
    {
        if (!trimmed.StartsWith('|'))
        {
            return false;
        }

        bool hasDash = false;
        foreach (char ch in trimmed)
        {
            if (ch == '-')
            {
                hasDash = true;
            }
            else if (ch is not ('|' or ':' or ' ' or '\t'))
            {
                return false;
            }
        }

        return hasDash;
    }

    private static bool TryParseTableRow(string trimmed, out string flattened)
    {
        flattened = string.Empty;
        if (!trimmed.StartsWith('|') || !trimmed.EndsWith('|') || trimmed.Length < 3)
        {
            return false;
        }

        string[] cells = trimmed.Trim('|').Split('|', StringSplitOptions.TrimEntries);
        List<string> nonEmpty = cells.Where(c => !string.IsNullOrWhiteSpace(c)).ToList();
        if (nonEmpty.Count == 0)
        {
            return false;
        }

        flattened = string.Join(" · ", nonEmpty);
        return true;
    }

    private static bool TryParseHeading(string trimmedStart, out int level, out string content)
    {
        level = 0;
        content = string.Empty;
        int hashes = 0;
        while (hashes < trimmedStart.Length && hashes < 6 && trimmedStart[hashes] == '#')
        {
            hashes++;
        }

        if (hashes == 0 || hashes >= trimmedStart.Length || trimmedStart[hashes] != ' ')
        {
            return false;
        }

        level = hashes;
        content = trimmedStart[(hashes + 1)..].Trim();
        return content.Length > 0;
    }

    private static void AppendInlineSpans(
        FormattedString formatted,
        string line,
        double fontSize,
        Color defaultColor,
        bool forceBold,
        Color? codeColor = null)
    {
        Color inlineAccent = codeColor ?? defaultColor;
        int i = 0;
        int plainStart = 0;

        void FlushPlain(int end)
        {
            if (end <= plainStart)
            {
                return;
            }

            formatted.Spans.Add(new Span
            {
                Text = line[plainStart..end],
                FontSize = fontSize,
                TextColor = defaultColor,
                FontFamily = forceBold ? "OpenSansSemibold" : "OpenSansRegular",
                FontAttributes = forceBold ? FontAttributes.Bold : FontAttributes.None
            });
        }

        while (i < line.Length)
        {
            if (line[i] == '`')
            {
                int close = line.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    FlushPlain(i);
                    formatted.Spans.Add(new Span
                    {
                        Text = line[(i + 1)..close],
                        FontSize = fontSize,
                        TextColor = inlineAccent,
                        FontFamily = "OpenSansSemibold"
                    });
                    i = close + 1;
                    plainStart = i;
                    continue;
                }
            }
            else if (i + 1 < line.Length && line[i] == '*' && line[i + 1] == '*')
            {
                int close = line.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    FlushPlain(i);
                    formatted.Spans.Add(new Span
                    {
                        Text = line[(i + 2)..close],
                        FontSize = fontSize,
                        TextColor = defaultColor,
                        FontFamily = "OpenSansSemibold",
                        FontAttributes = FontAttributes.Bold
                    });
                    i = close + 2;
                    plainStart = i;
                    continue;
                }
            }
            else if (line[i] == '*' && (i + 1 >= line.Length || line[i + 1] != '*'))
            {
                int close = line.IndexOf('*', i + 1);
                if (close > i + 1 && (close + 1 >= line.Length || line[close + 1] != '*'))
                {
                    FlushPlain(i);
                    formatted.Spans.Add(new Span
                    {
                        Text = line[(i + 1)..close],
                        FontSize = fontSize,
                        TextColor = defaultColor,
                        FontFamily = forceBold ? "OpenSansSemibold" : "OpenSansRegular",
                        FontAttributes = forceBold ? FontAttributes.Bold | FontAttributes.Italic : FontAttributes.Italic
                    });
                    i = close + 1;
                    plainStart = i;
                    continue;
                }
            }

            i++;
        }

        FlushPlain(line.Length);
    }

    private static Color ResolveColor(string key, string fallbackHex)
    {
        if (Application.Current?.Resources.TryGetValue(key, out object? val) == true && val is Color color)
        {
            return color;
        }

        return Color.FromArgb(fallbackHex);
    }
}
