using System.Diagnostics;
using Creoteca.Generation.Ingest;
using Creoteca.Render.Encoding;

namespace Creoteca.Generation.Tests;

public class AssetScreenTests
{
    internal static async Task<string> Image(string directory, string name, string args)
    {
        Directory.CreateDirectory(Path.Combine(directory, "images"));
        var file = $"images/{name}";
        var info = new ProcessStartInfo(FfmpegTools.Ffmpeg, $"-y -loglevel error {args} -frames:v 1 \"{Path.Combine(directory, file)}\"") { RedirectStandardError = true };
        using var process = Process.Start(info)!;
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        return file;
    }

    internal static string Folder() => Path.Combine(Path.GetTempPath(), $"creoteca-assets-{Guid.NewGuid():N}");

    static SiteAsset Asset(string file, string role = "content") => new("image-1", "image", role, file, null, 800, 800, null);

    [Fact]
    public async Task SharpPhotoIsKeptWithPreview()
    {
        var dir = Folder();
        var file = await Image(dir, "sharp.png", "-f lavfi -i testsrc2=size=800x800");

        var result = Assert.Single(await AssetScreen.ScreenAsync(dir, [Asset(file)]));

        Assert.Null(result.Reason);
        Assert.NotNull(result.Preview);
        var preview = Path.Combine(dir, "preview.jpg");
        await File.WriteAllBytesAsync(preview, result.Preview);
        var size = await MediaProbe.ImageSizeAsync(preview);
        Assert.Equal((AssetScreen.PreviewSide, AssetScreen.PreviewSide), size);
    }

    [Fact]
    public async Task ProductOnWhiteBackdropIsMarked()
    {
        var dir = Folder();
        var cutout = await Image(dir, "cutout.png", "-f lavfi -i testsrc=size=640x640 -vf pad=800:800:80:80:white");
        var full = await Image(dir, "full.png", "-f lavfi -i testsrc2=size=800x800");

        var results = await AssetScreen.ScreenAsync(dir, [Asset(cutout), Asset(full) with { Id = "image-2" }]);

        Assert.Null(results[0].Reason);
        Assert.Equal("white", results[0].Backdrop);
        Assert.Null(results[1].Backdrop);
    }

    [Fact]
    public async Task BlurredPhotoIsRejected()
    {
        var dir = Folder();
        var file = await Image(dir, "blurred.jpg", "-f lavfi -i testsrc2=size=800x800 -vf gblur=sigma=6");

        var result = Assert.Single(await AssetScreen.ScreenAsync(dir, [Asset(file)]));

        Assert.StartsWith("blurry", result.Reason);
    }

    [Fact]
    public async Task UpscaledSmallPhotoIsRejected()
    {
        var dir = Folder();
        var file = await Image(dir, "upscaled.jpg", "-f lavfi -i testsrc2=size=120x120 -vf scale=800:800");

        var result = Assert.Single(await AssetScreen.ScreenAsync(dir, [Asset(file)]));

        Assert.StartsWith("blurry", result.Reason);
    }

    [Fact]
    public async Task FlatPlaceholderIsRejected()
    {
        var dir = Folder();
        var file = await Image(dir, "flat.png", "-f lavfi -i color=c=0xF4F4F4:s=800x800 -vf drawbox=x=250:y=250:w=300:h=300:color=0xC8C8CC:t=fill");

        var result = Assert.Single(await AssetScreen.ScreenAsync(dir, [Asset(file)]));

        Assert.StartsWith("blank", result.Reason);
    }

    [Fact]
    public async Task BrokenFileIsRejected()
    {
        var dir = Folder();
        var file = await Image(dir, "broken.jpg", "-f lavfi -i testsrc2=size=800x800");
        var path = Path.Combine(dir, file);
        var bytes = await File.ReadAllBytesAsync(path);
        await File.WriteAllBytesAsync(path, bytes[..64]);

        var result = Assert.Single(await AssetScreen.ScreenAsync(dir, [Asset(file)]));

        Assert.StartsWith("not loaded", result.Reason);
    }

    [Fact]
    public async Task FlatLogoIsKept()
    {
        var dir = Folder();
        var file = await Image(dir, "logo.png", "-f lavfi -i color=c=0xFFFFFF:s=400x400 -vf drawbox=x=100:y=150:w=200:h=100:color=0xCC0908:t=fill");

        var result = Assert.Single(await AssetScreen.ScreenAsync(dir, [Asset(file, "logo")]));

        Assert.Null(result.Reason);
    }

    [Theory]
    [InlineData("https://shop.example/wp-content/uploads/woocommerce-placeholder.png", true)]
    [InlineData("https://shop.example/img/no-image.jpg", true)]
    [InlineData("https://shop.example/img/noimage_600.webp", true)]
    [InlineData("https://shop.example/upload/geto-v2-front.jpg", false)]
    public void PlaceholderUrlsAreRecognized(string url, bool placeholder) =>
        Assert.Equal(placeholder, AssetScreen.IsPlaceholder(url));
}
