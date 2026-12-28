using System.Text;
using Prosvet.Core;

namespace Prosvet.Zapret.Tests;

public sealed class UserSitesTests
{
    [Fact]
    public void MissingFileLoadsEmpty()
    {
        using var temp = new TempDir();
        var sites = new UserSites(new AppPaths(temp.Path));

        Assert.Empty(sites.Load());
    }

    [Fact]
    public void SaveWritesCommentAndPlaceholderEvenWhenEmpty()
    {
        using var temp = new TempDir();
        var sites = new UserSites(new AppPaths(temp.Path));

        sites.Save([]);

        var file = Path.Combine(temp.Path, "zapret", "lists", "list-general-user.txt");
        var bytes = File.ReadAllBytes(file);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Equal(UserSites.CommentLine + "\r\ndomain.example.abc\r\n", text);
        Assert.Empty(sites.Load());
    }

    [Fact]
    public void SaveNormalizesDomainsAndLoadConvertsPunycodeBack()
    {
        using var temp = new TempDir();
        var sites = new UserSites(new AppPaths(temp.Path));

        sites.Save([
            "https://www.Site.RU:443/page?x=1",
            "*.Example.COM",
            "ПРИМЕР.РФ",
            "пример.рф",
            "site.ru",
            "domain.example.abc",
            "",
            "  sub.example.org.  ",
        ]);

        var file = Path.Combine(temp.Path, "zapret", "lists", "list-general-user.txt");
        var text = File.ReadAllText(file, Encoding.UTF8);
        Assert.Equal(
            UserSites.CommentLine + "\r\n" +
            "domain.example.abc\r\n" +
            "site.ru\r\n" +
            "example.com\r\n" +
            "xn--e1afmkfd.xn--p1ai\r\n" +
            "sub.example.org\r\n",
            text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        Assert.Equal(["site.ru", "example.com", "пример.рф", "sub.example.org"], sites.Load());
    }

    [Fact]
    public void LoadHidesCommentsAndPlaceholder()
    {
        using var temp = new TempDir();
        var sites = new UserSites(new AppPaths(temp.Path));
        var dir = Path.Combine(temp.Path, "zapret", "lists");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "list-general-user.txt"),
            "# comment\r\n\r\ndomain.example.abc\r\nExample.COM\r\nhost.ru # inline\r\nxn--e1afmkfd.xn--p1ai\r\n",
            new UTF8Encoding(false));

        Assert.Equal(["example.com", "host.ru", "пример.рф"], sites.Load());
    }

    [Theory]
    [InlineData("not a site")]
    [InlineData("example")]
    [InlineData("http://")]
    [InlineData("bad-.com")]
    [InlineData("bad_host.com")]
    [InlineData("1.2.3.4")]
    [InlineData("site.ru:abc")]
    public void BadInputThrowsNamingFirstBadLine(string badLine)
    {
        using var temp = new TempDir();
        var sites = new UserSites(new AppPaths(temp.Path));
        sites.Save(["good.ru"]);
        var file = Path.Combine(temp.Path, "zapret", "lists", "list-general-user.txt");
        var before = File.ReadAllText(file);

        var error = Assert.Throws<UserFacingException>(() => sites.Save(["another.ru", badLine, "third.ru"]));

        Assert.Contains(badLine, error.Message);
        Assert.Equal(before, File.ReadAllText(file));
    }
}
