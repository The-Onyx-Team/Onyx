using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Onyx.App.Shared.Services.Learn;

/// <param name="Number">Cited in the text as <c>[1]</c>.</param>
public sealed record ArticleSource(int Number, string Text, string? Url);

/// <param name="Slug">The file name without <c>.md</c>; the page is <c>/learn/{Slug}</c>.</param>
/// <param name="Body">Markdown, see <see cref="ArticleMarkdown"/>.</param>
public sealed record Article(
    string Slug,
    string Title,
    string Summary,
    int Order,
    int Minutes,
    DateOnly Updated,
    string Body,
    IReadOnlyList<ArticleSource> Sources);

/// <summary>
/// The articles on the research behind Onyx, written as Markdown files in <c>Content/Articles</c> and embedded in
/// this assembly. Each starts with a front matter block:
/// <code>
/// ---
/// title: Why tracking helps
/// summary: One sentence for the list.
/// order: 1
/// minutes: 4
/// updated: 2026-12-07
/// sources:
/// - Harkin, B. et al. (2016). Does monitoring goal progress promote goal attainment? | https://doi.org/10.1037/bul0000025
/// ---
/// </code>
/// Sources are numbered in order; the text cites them as <c>[1]</c>, <c>[2]</c>.
/// </summary>
public static class ArticleLibrary
{
    private const string Prefix = "Onyx.App.Shared.Content.Articles.";

    private static readonly Lazy<IReadOnlyList<Article>> s_All = new(Load);

    public static IReadOnlyList<Article> All => s_All.Value;

    public static Article? Get(string? slug) =>
        All.FirstOrDefault(a => string.Equals(a.Slug, slug, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<Article> Load()
    {
        var assembly = typeof(ArticleLibrary).Assembly;
        return assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(Prefix, StringComparison.Ordinal) && n.EndsWith(".md", StringComparison.Ordinal))
            .Select(n => Parse(n[Prefix.Length..^3], Read(assembly, n)))
            .OrderBy(a => a.Order)
            .ThenBy(a => a.Title, StringComparer.Ordinal)
            .ToList();
    }

    private static string Read(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <exception cref="FormatException">The front matter is missing or incomplete.</exception>
    public static Article Parse(string slug, string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        if (lines.Length == 0 || lines[0].Trim() != "---")
            throw new FormatException($"Article {slug} has no front matter.");
        var end = Array.FindIndex(lines, 1, l => l.Trim() == "---");
        if (end < 0)
            throw new FormatException($"Article {slug}: the front matter isn't closed.");

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sources = new List<ArticleSource>();
        foreach (var line in lines[1..end])
        {
            if (line.TrimStart().StartsWith("- ", StringComparison.Ordinal))
            {
                var source = line.TrimStart()[2..].Trim();
                var bar = source.LastIndexOf(" | ", StringComparison.Ordinal);
                sources.Add(bar < 0
                    ? new ArticleSource(sources.Count + 1, source, null)
                    : new ArticleSource(sources.Count + 1, source[..bar].Trim(), source[(bar + 3)..].Trim()));
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon > 0)
                values[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        string Required(string key) => values.TryGetValue(key, out var v) && v.Length > 0
            ? v
            : throw new FormatException($"Article {slug} has no {key}.");

        return new Article(
            slug,
            Required("title"),
            Required("summary"),
            int.TryParse(values.GetValueOrDefault("order"), out var order) ? order : 100,
            int.TryParse(values.GetValueOrDefault("minutes"), out var minutes) ? minutes : 3,
            DateOnly.ParseExact(Required("updated"), "yyyy-MM-dd", CultureInfo.InvariantCulture),
            string.Join('\n', lines[(end + 1)..]).Trim(),
            sources);
    }
}

/// <summary>
/// Turns the small Markdown subset the articles use into HTML: <c>##</c> and <c>###</c> headings, paragraphs,
/// <c>-</c> and <c>1.</c> lists, <c>&gt;</c> quotes, <c>**bold**</c>, <c>*italic*</c>, <c>[text](https://…)</c>
/// links and citations <c>[1]</c>. Everything else is text: all input is HTML-encoded first, so an article can't
/// inject markup.
/// </summary>
public static partial class ArticleMarkdown
{
    /// <param name="sourceHref">Link of citation <c>n</c>, e.g. <c>n => $"learn/sleep#source-{n}"</c>.</param>
    public static string ToHtml(string markdown, Func<int, string> sourceHref)
    {
        var html = new StringBuilder();
        var paragraph = new List<string>();
        string? list = null;

        void FlushParagraph()
        {
            if (paragraph.Count == 0)
                return;
            html.Append("<p>").Append(Inline(string.Join(' ', paragraph), sourceHref)).Append("</p>\n");
            paragraph.Clear();
        }

        void CloseList()
        {
            if (list is null)
                return;
            html.Append("</").Append(list).Append(">\n");
            list = null;
        }

        void OpenList(string tag)
        {
            if (list == tag)
                return;
            CloseList();
            html.Append('<').Append(tag).Append(">\n");
            list = tag;
        }

        foreach (var raw in markdown.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                FlushParagraph();
                CloseList();
                continue;
            }

            if (line.StartsWith("### ", StringComparison.Ordinal) || line.StartsWith("## ", StringComparison.Ordinal))
            {
                FlushParagraph();
                CloseList();
                var level = line.StartsWith("### ", StringComparison.Ordinal) ? 3 : 2;
                html.Append($"<h{level}>").Append(Inline(line[(level + 1)..], sourceHref)).Append($"</h{level}>\n");
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                FlushParagraph();
                OpenList("ul");
                html.Append("<li>").Append(Inline(line[2..], sourceHref)).Append("</li>\n");
            }
            else if (OrderedItem().Match(line) is { Success: true } item)
            {
                FlushParagraph();
                OpenList("ol");
                html.Append("<li>").Append(Inline(item.Groups[1].Value, sourceHref)).Append("</li>\n");
            }
            else if (line.StartsWith("> ", StringComparison.Ordinal))
            {
                FlushParagraph();
                CloseList();
                html.Append("<blockquote>").Append(Inline(line[2..], sourceHref)).Append("</blockquote>\n");
            }
            else if (list is not null)
            {
                // A continuation line of a list item.
                var close = $"</li>\n";
                html.Length -= close.Length;
                html.Append(' ').Append(Inline(line, sourceHref)).Append(close);
            }
            else
            {
                paragraph.Add(line);
            }
        }

        FlushParagraph();
        CloseList();
        return html.ToString();
    }

    private static string Inline(string text, Func<int, string> sourceHref)
    {
        var encoded = WebUtility.HtmlEncode(text);
        encoded = Link().Replace(encoded, m =>
            $"<a href=\"{m.Groups[2].Value}\" target=\"_blank\" rel=\"noopener\">{m.Groups[1].Value}</a>");
        encoded = Citation().Replace(encoded, m =>
        {
            var numbers = m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries);
            return "<sup class=\"cite\">" + string.Join(", ", numbers.Select(n =>
                $"<a href=\"{WebUtility.HtmlEncode(sourceHref(int.Parse(n, CultureInfo.InvariantCulture)))}\">{n}</a>")) + "</sup>";
        });
        encoded = Bold().Replace(encoded, "<strong>$1</strong>");
        encoded = Italic().Replace(encoded, "<em>$1</em>");
        return encoded;
    }

    [GeneratedRegex(@"^\d+\.\s+(.*)$")]
    private static partial Regex OrderedItem();

    // Only absolute http(s) links; the URL was HTML-encoded with the rest, so it can't break out of the attribute.
    [GeneratedRegex(@"\[([^\]]+)\]\((https?://[^\s)""]+)\)")]
    private static partial Regex Link();

    // Takes the space before it along, so the number sits right after the word.
    [GeneratedRegex(@" ?\[(\d+(?:,\s*\d+)*)\]")]
    private static partial Regex Citation();

    [GeneratedRegex(@"\*\*(.+?)\*\*")]
    private static partial Regex Bold();

    [GeneratedRegex(@"(?<![\*\w])\*(?!\s)(.+?)(?<!\s)\*(?![\*\w])")]
    private static partial Regex Italic();
}
