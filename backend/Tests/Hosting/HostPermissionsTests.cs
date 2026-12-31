using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Infrastructure.Access;
using TemplateApp.Infrastructure.Hosting;
using TemplateApp.Tests.Support.Hosts;
using Xunit;

namespace TemplateApp.Tests.Hosting;

public sealed class HostPermissionsTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fixture;

    public HostPermissionsTests(ApiFixture fixture) => _fixture = fixture;

    [Fact]
    public void TheMonolith_GathersTheDeclarationsOfItsOwnFeatures()
    {
        string[] declared = [.. _fixture.Services.GetRequiredService<HostPermissions>().All.Select(declaration => declaration.Feature)];

        Assert.NotEmpty(declared);
        Assert.Subset(_fixture.Services.GetRequiredService<HostFeatures>().Names.ToHashSet(StringComparer.Ordinal), declared.ToHashSet(StringComparer.Ordinal));
    }
}
