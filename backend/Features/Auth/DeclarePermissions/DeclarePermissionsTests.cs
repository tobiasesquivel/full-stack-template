using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Infrastructure.Access;
using TemplateApp.Infrastructure.Hosting;
using TemplateApp.Infrastructure.Persistence;
using TemplateApp.Tests.Support.Hosts;
using Xunit;

namespace TemplateApp.Features.Auth.DeclarePermissions;

public sealed class DeclarePermissionsTests : IClassFixture<ApiFixture>
{
    private const string Route = "internal/v1/feature-permissions/";

    private readonly ApiFixture _fixture;
    private readonly string _server;

    public DeclarePermissionsTests(ApiFixture fixture, PostgresFixture postgres)
    {
        _fixture = fixture;
        _server = postgres.ConnectionString;
    }

    [Theory]
    [InlineData("{remota}", "Permissions.Users.Manage", "User", "a feature declares only its own permissions")]
    [InlineData("{remota}", "Permissions.{remota}.read", "User", "a feature declares only its own permissions")]
    [InlineData("{remota}", "Permissions.{remota}.Read\n", "User", "a feature declares only its own permissions")]
    [InlineData("{remota}", "Permissions.{remota}.Read", "Owner", "names the unknown role 'Owner'")]
    [InlineData("probe", "Permissions.probe.Read", "User", "must be a PascalCase name")]
    [InlineData("Users", "Permissions.Users.Manage", "User", "runs in this process")]
    [InlineData("Health", "Permissions.Health.Read", "User", "runs in this process")]
    public async Task AnInvalidDeclaration_Answers400_AndChangesNothing(string feature, string permission, string role, string problem)
    {
        string remote = RemoteFeature(_fixture.Services);
        feature = feature.Replace("{remota}", remote, StringComparison.Ordinal);
        permission = permission.Replace("{remota}", remote, StringComparison.Ordinal);
        using HttpClient monolith = _fixture.CreateMonolithClient();
        List<string> before = await GrantsAsync(_fixture.Services);

        using HttpResponseMessage response = await DeclareAsync(_fixture.Services, monolith, feature, Grant(permission, role));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(problem, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(before, await GrantsAsync(_fixture.Services));
    }

    [Fact]
    public async Task ADeclarationNotSealedWithTheseKeys_Expired_OrForAnotherFeature_Answers403_AndChangesNothing()
    {
        using HttpClient monolith = _fixture.CreateMonolithClient();
        IDataProtectionProvider keys = _fixture.Services.GetRequiredService<IDataProtectionProvider>();
        string remote = RemoteFeature(_fixture.Services);
        FeaturePermissions escalation = new(remote, [Grant($"Permissions.{remote}.Delete", "User")]);
        List<string> before = await GrantsAsync(_fixture.Services);

        string?[] seals =
        [
            null,
            "not-a-seal",
            PermissionDeclarationSeal.Seal(AnotherDeployment(), escalation),
            PermissionDeclarationSeal.Seal(keys, escalation, DateTimeOffset.UtcNow.AddMinutes(-1)),
        ];
        foreach (string? seal in seals)
        {
            using HttpResponseMessage response = await SendAsync(monolith, remote, seal);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Contains("Auth.DeclarationNotTrusted", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }

        using (HttpResponseMessage elsewhere = await SendAsync(monolith, RemoteFeature(_fixture.Services, "Otra"), PermissionDeclarationSeal.Seal(keys, escalation)))
            Assert.Equal(HttpStatusCode.Forbidden, elsewhere.StatusCode);

        Assert.Equal(before, await GrantsAsync(_fixture.Services));
    }

    [Fact]
    public async Task ADeclarationTwice_Answers204_AndGrantsEachPermissionOnce()
    {
        using ApiPair api = await FreshApiAsync();
        string remote = RemoteFeature(api.Monolith.Services);
        using HttpClient monolith = api.CreateMonolithClient();

        using (HttpResponseMessage first = await DeclareAsync(api.Monolith.Services, monolith, remote, Grant($"Permissions.{remote}.Read", "User", "Admin")))
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        using (HttpResponseMessage second = await DeclareAsync(api.Monolith.Services, monolith, remote, Grant($"Permissions.{remote}.Read", "User", "Admin")))
            Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);

        Assert.Equal([$"Admin:Permissions.{remote}.Read", $"User:Permissions.{remote}.Read"], await GrantsAsync(api.Monolith.Services, $"Permissions.{remote}."));
    }

    [Fact]
    public async Task ADeclaration_OnlyAdds_AndLeavesTheOtherFeaturesAlone()
    {
        using ApiPair api = await FreshApiAsync();
        string remote = RemoteFeature(api.Monolith.Services);
        using HttpClient monolith = api.CreateMonolithClient();
        List<string> others = await GrantsAsync(api.Monolith.Services);

        using (HttpResponseMessage first = await DeclareAsync(api.Monolith.Services, monolith, remote, Grant($"Permissions.{remote}.Read", "Admin")))
            Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        using (HttpResponseMessage wider = await DeclareAsync(api.Monolith.Services, monolith, remote, Grant($"Permissions.{remote}.Read", "User", "Admin")))
            Assert.Equal(HttpStatusCode.NoContent, wider.StatusCode);
        Assert.Equal([$"Admin:Permissions.{remote}.Read", $"User:Permissions.{remote}.Read"], await GrantsAsync(api.Monolith.Services, $"Permissions.{remote}."));

        using (HttpResponseMessage older = await DeclareAsync(api.Monolith.Services, monolith, remote))
            Assert.Equal(HttpStatusCode.NoContent, older.StatusCode);
        Assert.Equal([$"Admin:Permissions.{remote}.Read", $"User:Permissions.{remote}.Read"], await GrantsAsync(api.Monolith.Services, $"Permissions.{remote}."));
        List<string> after = await GrantsAsync(api.Monolith.Services);
        Assert.Equal(others, after.Where(grant => !grant.Contains($":Permissions.{remote}.", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task DeclarationsRunningTogether_GrantEachPermissionOnce()
    {
        using ApiPair api = await FreshApiAsync();
        string remote = RemoteFeature(api.Monolith.Services);
        TaskCompletionSource start = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<HttpStatusCode>[] declarations = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(async () =>
            {
                using HttpClient monolith = api.CreateMonolithClient();
                await start.Task;
                using HttpResponseMessage response = await DeclareAsync(api.Monolith.Services, monolith, remote, Grant($"Permissions.{remote}.Read", "User", "Admin", "SuperAdmin"));
                return response.StatusCode;
            }))
            .ToArray();
        start.SetResult();

        Assert.All(await Task.WhenAll(declarations), status => Assert.Equal(HttpStatusCode.NoContent, status));
        Assert.Equal(
            [$"Admin:Permissions.{remote}.Read", $"SuperAdmin:Permissions.{remote}.Read", $"User:Permissions.{remote}.Read"],
            await GrantsAsync(api.Monolith.Services, $"Permissions.{remote}."));
    }

    private async Task<ApiPair> FreshApiAsync()
    {
        ApiPair api = new(await TestDatabases.CreateEmptyAsync(_server), new Dictionary<string, string>(), _ => { });
        api.Start();
        return api;
    }

    private static string RemoteFeature(IServiceProvider services, string stem = "Remota")
    {
        IReadOnlyList<string> local = services.GetRequiredService<HostFeatures>().Names;
        return Enumerable.Range(0, local.Count + 1).Select(extra => stem + new string('X', extra)).First(name => !local.Contains(name, StringComparer.Ordinal));
    }

    private static IDataProtectionProvider AnotherDeployment() =>
        DataProtectionProvider.Create(Directory.CreateTempSubdirectory("another-deployment-keys"), builder => builder.SetApplicationName("TemplateApp"));

    private static PermissionGrant Grant(string permission, params string[] roles) => new(permission, roles);

    private static Task<HttpResponseMessage> DeclareAsync(IServiceProvider services, HttpClient monolith, string feature, params PermissionGrant[] grants) =>
        SendAsync(monolith, feature, PermissionDeclarationSeal.Seal(services.GetRequiredService<IDataProtectionProvider>(), new FeaturePermissions(feature, grants)));

    private static Task<HttpResponseMessage> SendAsync(HttpClient monolith, string feature, string? seal) =>
        monolith.PutAsJsonAsync(Route + feature, new { seal }, TestContext.Current.CancellationToken);

    private static async Task<List<string>> GrantsAsync(IServiceProvider services, string prefix = "")
    {
        using IServiceScope scope = services.CreateScope();
        PlatformDbContext db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        string pattern = prefix + "%";
        return await db.Database
            .SqlQuery<string>($"""
                SELECT r."Name" || ':' || c."ClaimValue" AS "Value"
                FROM auth."AspNetRoleClaims" c JOIN auth."AspNetRoles" r ON r."Id" = c."RoleId"
                WHERE c."ClaimType" = 'permission' AND c."ClaimValue" LIKE {pattern}
                ORDER BY 1
                """)
            .ToListAsync(TestContext.Current.CancellationToken);
    }
}
