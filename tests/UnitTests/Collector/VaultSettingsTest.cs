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
}
