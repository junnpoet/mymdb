using MyMdb.Core.Parsing;

namespace MyMdb.Core.Tests;

public sealed class ExternalUriTests
{
    [Theory]
    [InlineData("https://www.netflix.com/es/title/81388090", "https://www.netflix.com/es/title/81388090")]
    [InlineData("http://www.vforvendetta.com", "http://www.vforvendetta.com/")]
    [InlineData("  https://bflix.to/movie/test  ", "https://bflix.to/movie/test")]
    [InlineData("www.youtube.com/watch?v=mSY_NbSmaUI", "https://www.youtube.com/watch?v=mSY_NbSmaUI")]
    [InlineData("//www.youtube.com/watch?v=mSY_NbSmaUI", "https://www.youtube.com/watch?v=mSY_NbSmaUI")]
    public void TryParseHttp_ValidLinks_NormalizesToAbsoluteHttpUri(string input, string expectedAbsoluteUri)
    {
        var ok = ExternalUri.TryParseHttp(input, out var uri);

        Assert.True(ok);
        Assert.NotNull(uri);
        Assert.Equal(expectedAbsoluteUri, uri.AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Netflix")]
    [InlineData("Disco externo")]
    [InlineData(@"D:\Movies\Matrix.mkv")]
    [InlineData("/home/user/movie.mp4")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("mailto:user@example.com")]
    [InlineData("ftp://example.com/movie.mkv")]
    public void TryParseHttp_InvalidOrNonHttpInputs_ReturnsFalse(string? input)
    {
        var ok = ExternalUri.TryParseHttp(input, out var uri);

        Assert.False(ok);
        Assert.Null(uri);
    }

    [Fact]
    public void TryParseHttp_RealFixtureLinks_AllParseAsHttpOrHttps()
    {
        var fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "emdb.dat");
        using var stream = File.OpenRead(fixturePath);
        var catalog = new EmdbParser().Parse(stream);

        var links = catalog.Entries
            .SelectMany(e => new[] { e.TrailerUrl, e.WebLink, e.Location })
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .ToList();

        Assert.NotEmpty(links);
        foreach (var raw in links)
        {
            Assert.True(
                ExternalUri.TryParseHttp(raw, out var uri),
                $"Expected fixture link '{raw}' to parse as a valid HTTP(S) URI.");
            Assert.Contains(uri!.Scheme, new[] { Uri.UriSchemeHttp, Uri.UriSchemeHttps });
        }
    }
}
