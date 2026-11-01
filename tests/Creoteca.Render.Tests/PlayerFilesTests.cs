using System.Text.Json;
using Creoteca.Render.Capture;

namespace Creoteca.Render.Tests;

public class PlayerFilesTests
{
    [Theory]
    [InlineData("player.html", "text/html")]
    [InlineData("player.js", "text/javascript")]
    [InlineData("player.css", "text/css")]
    public void ServesEmbeddedPlayer(string name, string contentType)
    {
        var file = PlayerFiles.Read(name);

        Assert.NotNull(file);
        Assert.StartsWith(contentType, file.ContentType);
        Assert.NotEmpty(file.Bytes);
    }

    [Fact]
    public void UnknownPlayerFileIsMissing()
    {
        Assert.Null(PlayerFiles.Read("secret.txt"));
    }

    [Fact]
    public void ResolvesLibraryAndDocumentFiles()
    {
        Assert.NotNull(PlayerFiles.Resolve(PlayerFiles.LibraryRoot, "fonts/inter/inter-latin-400-normal.woff2"));
        Assert.NotNull(PlayerFiles.Resolve(Repo.Path("fixtures/scenes"), "assets/leaf-logo.svg"));
    }

    [Theory]
    [InlineData("../logo-cta.json")]
    [InlineData("assets/../../scenes/logo-cta.json")]
    [InlineData("..\\..\\CLAUDE.md")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("assets/missing.svg")]
    public void RejectsPathsOutsideRootOrMissing(string relative)
    {
        Assert.Null(PlayerFiles.Resolve(Repo.Path("fixtures/scenes/assets"), relative));
    }

    [Fact]
    public void TargetJsonMatchesPlayerContract()
    {
        var json = JsonDocument.Parse(TestTargets.Get("vk", "9x16", 15).PlayerJson()).RootElement;

        Assert.Equal("9x16", json.GetProperty("format").GetString());
        Assert.Equal(1920, json.GetProperty("height").GetInt32());
        Assert.Equal(15, json.GetProperty("duration").GetInt32());
        Assert.Equal(0.25, json.GetProperty("safe").GetProperty("bottom").GetDouble());
    }
}
