using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Desk.Reporting;

/// <summary>
/// Small renderer for the model card and the risk register. It escapes HTML first.
/// </summary>
public static partial class MarkdownLite
{
    public static string ToHtml(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var html = new StringBuilder();
        var index = 0;
        while (index < lines.Length)
        {
            var line = lines[index];
            if (string.IsNullOrWhiteSpace(line))
            {
                index++;
                continue;
            }

            if (line.StartsWith("|", StringComparison.Ordinal))
            {
                var table = new List<string>();
                while (index < lines.Length && lines[index].StartsWith("|", StringComparison.Ordinal))
                {
                    table.Add(lines[index]);
                    index++;
                }

                html.Append(Table(table));
                continue;
            }

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                html.Append("<h3>").Append(Inline(line[4..])).Append("</h3>");
                index++;
                continue;
            }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                html.Append("<h2>").Append(Inline(line[3..])).Append("</h2>");
                index++;
                continue;
            }

            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                html.Append("<h1>").Append(Inline(line[2..])).Append("</h1>");
                index++;
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                html.Append("<ul>");
                while (index < lines.Length && lines[index].StartsWith("- ", StringComparison.Ordinal))
                {
                    html.Append("<li>").Append(Inline(lines[index][2..])).Append("</li>");
                    index++;
                }

                html.Append("</ul>");
                continue;
            }

            var paragraph = new List<string>();
            while (index < lines.Length
                   && !string.IsNullOrWhiteSpace(lines[index])
                   && !lines[index].StartsWith("#", StringComparison.Ordinal)
                   && !lines[index].StartsWith("|", StringComparison.Ordinal)
                   && !lines[index].StartsWith("- ", StringComparison.Ordinal))
            {
                paragraph.Add(lines[index]);
                index++;
            }

            html.Append("<p>").Append(Inline(string.Join(" ", paragraph))).Append("</p>");
        }

        return html.ToString();
    }

    private static string Table(IReadOnlyList<string> lines)
    {
        var html = new StringBuilder();
        html.Append("<table>");
        var body = false;
        foreach (var line in lines)
        {
            var cells = line.Trim().Trim('|').Split('|');
            if (cells.All(cell => Separator().IsMatch(cell.Trim())))
            {
                continue;
            }

            if (!body)
            {
                html.Append("<thead><tr>");
                foreach (var cell in cells)
                {
                    html.Append("<th>").Append(Inline(cell.Trim())).Append("</th>");
                }

                html.Append("</tr></thead><tbody>");
                body = true;
                continue;
            }

            html.Append("<tr>");
            foreach (var cell in cells)
            {
                html.Append("<td>").Append(Inline(cell.Trim())).Append("</td>");
            }

            html.Append("</tr>");
        }

        if (body)
        {
            html.Append("</tbody>");
        }

        html.Append("</table>");
        return html.ToString();
    }

    private static string Inline(string text)
    {
        var encoded = WebUtility.HtmlEncode(text);
        encoded = Bold().Replace(encoded, "<strong>$1</strong>");
        encoded = Code().Replace(encoded, "<code>$1</code>");
        encoded = Link().Replace(encoded, match =>
        {
            var label = match.Groups[1].Value;
            var href = match.Groups[2].Value;
            if (!href.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                && !href.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                return label;
            }

            return $"<a href=\"{href}\">{label}</a>";
        });
        return encoded;
    }

    [GeneratedRegex(@"\*\*(.+?)\*\*")]
    private static partial Regex Bold();

    [GeneratedRegex(@"`([^`]+)`")]
    private static partial Regex Code();

    [GeneratedRegex(@"\[([^\]]+)\]\(([^)]+)\)")]
    private static partial Regex Link();

    [GeneratedRegex(@"^:?-{3,}:?$")]
    private static partial Regex Separator();
}
