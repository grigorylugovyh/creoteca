using Creoteca.Render.Capture;
using Creoteca.Render.Model;
using Creoteca.Render.Platforms;

namespace Creoteca.Render.Tests;

static class TestTargets
{
    public static readonly PlatformProfiles Profiles = PlatformProfiles.Load(Repo.Path("platforms"));

    public static RenderTarget Get(string platform, string format, int duration) =>
        RenderTargets.Resolve(new Targets([platform], [format], [duration]), Profiles).Targets.Single();
}
