using EdVektor.Services.Feedback;
using Xunit;

namespace EdVektor.Services.Tests;

public class BugReportTests
{
    [Fact]
    public void UrlPointsAtNewIssueWithTitleAndLabel()
    {
        var url = BugReport.Url(new("Map crashes", "It closed", "Open the map", null));
        Assert.StartsWith("https://github.com/WeeRuz/ed-vektor/issues/new?labels=bug&title=Map%20crashes&body=", url);
        Assert.Contains("It%20closed", url);
    }

    [Fact]
    public void EmptyFieldsGetPlaceholders()
    {
        var input = new BugReport.Input("  ", "", "", "- ED Vektor: v1");
        Assert.Equal("Bug report", BugReport.Title(input));
        var body = BugReport.Body(input);
        Assert.Contains("not filled in", body);
        Assert.Contains("About my setup", body);
    }

    [Fact]
    public void InfoIsLeftOutWhenNull()
    {
        Assert.DoesNotContain("About my setup", BugReport.Body(new("t", "a", "b", null)));
    }

    [Fact]
    public void CleanDropsControlAndDirectionMarksButKeepsSpecials()
    {
        Assert.Equal("a b % @ å", BugReport.Clean("a\u0007 b ‮% @ å", 100));
        Assert.Equal("one two", BugReport.Clean("one\r\ntwo", 100, keepNewlines: false));
    }

    [Fact]
    public void LongTextStaysInsideTheLinkLimit()
    {
        var url = BugReport.Url(new("t", new string('å', 2000), new string('ö', 2000), "- x"));
        Assert.True(url.Length <= 7500);
        Assert.Contains("cut", Uri.UnescapeDataString(url));
    }
}
