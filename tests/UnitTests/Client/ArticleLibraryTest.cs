using System.Text.RegularExpressions;
using JetBrains.Annotations;
using Onyx.App.Shared.Services.Learn;
using Shouldly;
using Xunit;

namespace UnitTests.Client;

[TestSubject(typeof(ArticleLibrary))]
public class ArticleLibraryTest
{
    public static TheoryData<string> Slugs()
    {
        var data = new TheoryData<string>();
        foreach (var article in ArticleLibrary.All)
            data.Add(article.Slug);
        return data;
    }

    [Fact]
    public void Articles_AreEmbedded_WithUniqueSlugs()
    {
        ArticleLibrary.All.Count.ShouldBeGreaterThanOrEqualTo(6);
        ArticleLibrary.All.Select(a => a.Slug).ShouldBeUnique();
        ArticleLibrary.All.ShouldAllBe(a => Regex.IsMatch(a.Slug, "^[a-z0-9-]+$"));
        ArticleLibrary.Get("SLEEP").ShouldNotBeNull();
        ArticleLibrary.Get("nope").ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(Slugs))]
    public void EveryCitationHasASource_AndEverySourceIsCited(string slug)
    {
        var article = ArticleLibrary.Get(slug)!;
        article.Sources.ShouldNotBeEmpty();
        article.Sources.ShouldAllBe(s => s.Url != null && s.Url.StartsWith("https://"));

        var cited = Regex.Matches(article.Body, @"\[(\d+(?:,\s*\d+)*)\]")
            .SelectMany(m => m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries).Select(int.Parse))
            .ToHashSet();
        cited.ShouldBe(article.Sources.Select(s => s.Number).ToHashSet(), ignoreOrder: true);
    }

    [Fact]
    public void Parse_ReadsFrontMatterAndNumbersSources()
    {
        var article = ArticleLibrary.Parse("test", """
            ---
            title: A title
            summary: A summary
            order: 2
            updated: 2026-12-07
            sources:
            - First source | https://doi.org/10.1/a
            - Second source, no link
            ---
            Body [1], [2].
            """);

        article.Title.ShouldBe("A title");
        article.Order.ShouldBe(2);
        article.Minutes.ShouldBe(3);
        article.Updated.ShouldBe(new DateOnly(2026, 12, 7));
        article.Body.ShouldBe("Body [1], [2].");
        article.Sources.ShouldBe([new ArticleSource(1, "First source", "https://doi.org/10.1/a"), new ArticleSource(2, "Second source, no link", null)]);

        Should.Throw<FormatException>(() => ArticleLibrary.Parse("x", "No front matter"));
        Should.Throw<FormatException>(() => ArticleLibrary.Parse("x", "---\ntitle: T\n---\nBody"));
    }

    [Fact]
    public void Markdown_RendersTheSubset()
    {
        var html = ArticleMarkdown.ToHtml("""
            ## Heading
            A **bold** and *italic* line
            that continues [1, 2].

            - one
            - two [Link](https://example.com/a?b=1&c=2)

            1. first
            2. second
            > quoted
            """, n => $"learn/x#source-{n}");

        html.ShouldContain("<h2>Heading</h2>");
        html.ShouldContain("<p>A <strong>bold</strong> and <em>italic</em> line that continues<sup class=\"cite\">" +
                           "<a href=\"learn/x#source-1\">1</a>, <a href=\"learn/x#source-2\">2</a></sup>.</p>");
        html.ShouldContain("<ul>\n<li>one</li>\n<li>two <a href=\"https://example.com/a?b=1&amp;c=2\" target=\"_blank\" rel=\"noopener\">Link</a></li>\n</ul>");
        html.ShouldContain("<ol>\n<li>first</li>\n<li>second</li>\n</ol>");
        html.ShouldContain("<blockquote>quoted</blockquote>");
    }

    [Fact]
    public void Markdown_EscapesHtml_AndOnlyLinksToWebAddresses()
    {
        var html = ArticleMarkdown.ToHtml("<script>alert(1)</script> [x](javascript:alert(1)) [y](https://a.example/\"onmouseover=\")",
            n => $"#{n}");

        html.ShouldNotContain("<script>");
        html.ShouldContain("&lt;script&gt;");
        html.ShouldNotContain("href=\"javascript");
        html.ShouldNotContain("\"onmouseover");
    }
}
