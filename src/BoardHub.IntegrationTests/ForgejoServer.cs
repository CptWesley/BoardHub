using BoardHub.Forgejo;

namespace BoardHub.IntegrationTests;

public sealed class ForgejoServer : GiteaServer
{
    protected override string Image => "codeberg.org/forgejo/forgejo:17.0.5";

    protected override string Name => "boardhub-forgejo";

    protected override int ReusePort => 18082;

    public override IPlatform CreatePlatform(string? token, IPlatformRequestCache? cache = null) => new ForgejoPlatform(new()
    {
        BaseAddress = BaseAddress,
        Authentication = token is null ? null : new ForgejoPatAuthentication(token),
        Cache = cache,
    });
}
