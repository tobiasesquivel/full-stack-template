using System.Globalization;
using System.Text.RegularExpressions;
using TemplateApp.Infrastructure.Http;
using TemplateApp.Infrastructure.Http.Remote;
using TemplateApp.Tests.Support;
using Xunit;

namespace TemplateApp.Tests.Remote;

public sealed partial class TimeoutCascadeTests
{
    private const int SequentialRemoteCallsPerRequest = 2;

    private static readonly TimeSpan NginxDefaultReadTimeout = TimeSpan.FromSeconds(60);

    [Fact]
    public void EachLevelGivesUpBeforeTheLevelThatCallsIt()
    {
        RemoteServiceOptions client = new();
        TimeSpan worstCase = client.TotalTimeout * SequentialRemoteCallsPerRequest;
        TimeSpan nginx = NginxReadTimeout();

        Assert.True(client.Timeout < client.TotalTimeout, $"attempt {client.Timeout} must be shorter than the total {client.TotalTimeout}");
        Assert.True(worstCase < ApiRequestTimeouts.Default, $"{SequentialRemoteCallsPerRequest} calls of {client.TotalTimeout} must end before the API gives up ({ApiRequestTimeouts.Default})");
        Assert.True(ApiRequestTimeouts.Default < nginx, $"the API ({ApiRequestTimeouts.Default}) must give up before nginx ({nginx})");
    }

    [Fact]
    public void ComposeDoesNotOverrideTheTimeouts()
    {
        string compose = File.ReadAllText(Path.Combine(RepositoryRoot.Path, "compose.yaml"));

        Assert.DoesNotMatch(ComposeTimeoutOverride(), compose);
    }

    private static TimeSpan NginxReadTimeout()
    {
        string settings = Path.Combine(RepositoryRoot.Path, "frontend", "nginx.conf");
        Match setting = File.Exists(settings) ? NginxReadTimeoutSetting().Match(File.ReadAllText(settings)) : Match.Empty;
        return setting.Success
            ? TimeSpan.FromSeconds(int.Parse(setting.Groups[1].Value, CultureInfo.InvariantCulture))
            : NginxDefaultReadTimeout;
    }

    [GeneratedRegex(@"proxy_read_timeout\s+(\d+)s?\s*;")]
    private static partial Regex NginxReadTimeoutSetting();

    [GeneratedRegex(@"Services__\w+__\w*Timeout")]
    private static partial Regex ComposeTimeoutOverride();
}
