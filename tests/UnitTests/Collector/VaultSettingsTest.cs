using System.Text.Json;
using JetBrains.Annotations;
using Onyx.Collector.Core.Crypto;
using Shouldly;
using Xunit;

namespace UnitTests.Collector;

[TestSubject(typeof(VaultSettings))]
public class VaultSettingsTest
{
    [Theory]
    [InlineData("#b4532a", "#B4532A")]
    [InlineData("B4532A", "#B4532A")]
    [InlineData(" #abc ", "#AABBCC")]
    [InlineData("#12345", null)]
    [InlineData("#GGGGGG", null)]
    [InlineData("red; background: url(x)", null)]
    [InlineData(null, null)]
    public void NormalizeColor_AcceptsHexCodesOnly(string? color, string? expected) =>
        CategorySettings.NormalizeColor(color).ShouldBe(expected);

    [Fact]
    public void HiddenCategories_MatchIgnoringCase()
    {
        var settings = VaultSettings.CreateDefault();
        settings.Categories.Single(c => c.Name == "Video").Hidden = true;

        settings.IsCategoryHidden("video").ShouldBeTrue();
        settings.IsCategoryHidden("Social").ShouldBeFalse();
        settings.IsCategoryHidden(null).ShouldBeFalse();
    }

    [Fact]
    public void NewFields_RoundTrip_AndStayOutOfOldDocumentsWhenUnused()
    {
        var settings = VaultSettings.CreateDefault();
        var plain = JsonSerializer.Serialize(settings);
        plain.ShouldNotContain("\"hidden\"");
        plain.ShouldNotContain("\"block\"");

        settings.Categories[0].Hidden = true;
        settings.Focus.Block = true;
        settings.CustomReports.Add(new CustomReportSettings
        {
            Charts = [new CustomChartSettings { Kind = ChartKind.Share, Measure = ChartMeasure.Opens, Split = ChartSplit.Website, Top = 3 }]
        });

        var json = JsonSerializer.Serialize(settings);
        json.ShouldContain("\"kind\":\"Share\"");
        var read = JsonSerializer.Deserialize<VaultSettings>(json)!;
        read.Categories[0].Hidden.ShouldBeTrue();
        read.Focus.Block.ShouldBeTrue();
        var chart = read.CustomReports.Single().Charts.Single();
        (chart.Kind, chart.Measure, chart.Split, chart.Top).ShouldBe((ChartKind.Share, ChartMeasure.Opens, ChartSplit.Website, 3));

        // Reports saved before charts existed have none.
        JsonSerializer.Deserialize<CustomReportSettings>("{\"title\":\"Old\"}")!.Charts.ShouldBeEmpty();
    }

    [Theory]
    [InlineData("youtube.com", "Video")]
    [InlineData("m.youtube.com", "Video")]
    [InlineData("music.youtube.com", "Music & Audio")]
    [InlineData("a.music.youtube.com", "Music & Audio")]
    [InlineData("notyoutube.com", null)]
    [InlineData("com", null)]
    [InlineData(null, null)]
    public void WebsiteOf_UsesTheClosestConfiguredDomain(string? domain, string? category)
    {
        var settings = new VaultSettings
        {
            Websites =
            {
                ["youtube.com"] = new WebsiteSettings { Category = "Video", App = "YouTube" },
                ["music.youtube.com"] = new WebsiteSettings { Category = "Music & Audio" }
            }
        };

        settings.WebsiteOf(domain)?.Category.ShouldBe(category);
        if (category is null)
            settings.WebsiteOf(domain).ShouldBeNull();
    }

    [Fact]
    public void Websites_RoundTrip_WithoutEmptyFields()
    {
        var settings = new VaultSettings { Websites = { ["github.com"] = new WebsiteSettings { Category = "Development" } } };

        var json = JsonSerializer.Serialize(settings);
        json.ShouldContain("\"websites\":{\"github.com\":{\"category\":\"Development\"}}");

        JsonSerializer.Deserialize<VaultSettings>(json)!.Websites["github.com"].Category.ShouldBe("Development");
    }

    [Fact]
    public void SettingsOfNewerVersions_SurviveASaveByThisOne()
    {
        const string fromNewerClient = """{"apps":{},"badges":[{"id":"week-1h","earned":"2026-12-01"}],"future":42}""";

        var settings = JsonSerializer.Deserialize<VaultSettings>(fromNewerClient)!;
        settings.Sharing.Level = ShareLevel.Categories;
        var saved = JsonSerializer.Serialize(settings);

        saved.ShouldContain("\"future\":42");
        saved.ShouldContain("\"badges\":[{\"id\":\"week-1h\"");
    }
}
