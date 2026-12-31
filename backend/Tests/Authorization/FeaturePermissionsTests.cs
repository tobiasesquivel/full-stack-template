using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TemplateApp.Features.Auth.Access;
using TemplateApp.Features.Tasks.Access;
using TemplateApp.Hosts.Monolith;
using TemplateApp.Infrastructure.Access;
using TemplateApp.Infrastructure.Persistence;
using TemplateApp.Tests.Support.Clients;
using TemplateApp.Tests.Support.Hosts;
using Xunit;

namespace TemplateApp.Tests.Authorization;

public sealed class FeaturePermissionsTests : IClassFixture<ApiFixture>
{
    private static readonly string[] UserPermissions =
    [
        "Permissions.Projects.Create",
        "Permissions.Tasks.Create",
    ];

    private static readonly string[] AdminPermissions =
    [
        "Permissions.Projects.Read",
        "Permissions.Projects.Update",
        "Permissions.Tasks.Create",
        "Permissions.Tasks.Delete",
        "Permissions.Tasks.Read",
        "Permissions.Tasks.Update",
        "Permissions.Users.Read",
    ];

    private static readonly string[] SuperAdminPermissions =
    [
        "Permissions.Projects.Create",
        "Permissions.Projects.Read",
        "Permissions.Projects.Update",
        "Permissions.Tasks.Create",
        "Permissions.Tasks.Delete",
        "Permissions.Tasks.Read",
        "Permissions.Tasks.Update",
        "Permissions.Users.Manage",
        "Permissions.Users.Read",
    ];

    private readonly ApiFixture _fixture;
    private readonly string _server;

    public FeaturePermissionsTests(ApiFixture fixture, PostgresFixture postgres)
    {
        _fixture = fixture;
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task EachRole_KeepsItsPermissions_InTheSessionCheck()
    {
        string user = await RegisterWithOnlyRoleAsync(AppRoles.User);
        string admin = await RegisterWithOnlyRoleAsync(AppRoles.Admin);
        string superAdmin = await RegisterWithOnlyRoleAsync(AppRoles.SuperAdmin);

        Assert.Equal(UserPermissions, await SessionPermissionsAsync(user));
        Assert.Equal(AdminPermissions, await SessionPermissionsAsync(admin));
        Assert.Equal(SuperAdminPermissions, await SessionPermissionsAsync(superAdmin));
    }

    [Fact]
    public async Task ALocalDeclaration_WithAnotherFeaturesPermission_StopsTheSeeder_BeforeTouchingTheRoles()
    {
        string database = await TestDatabases.CreateEmptyAsync(_server);
        using WebApplicationFactory<MonolithHost> monolith = ApiFixture.CreateFactory(database);
        using IServiceScope scope = monolith.Services.CreateScope();
        await DeleteRolesAsync(database);
        PermissionCatalog catalog = scope.ServiceProvider.GetRequiredService<PermissionCatalog>();
        FeaturePermissions foreign = new("Users", [new(TasksPermissions.Read, [AppRoles.User])]);
        HostPermissions local = scope.ServiceProvider.GetRequiredService<HostPermissions>();

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new RoleSeeder(catalog, new HostPermissions([.. local.All, foreign])).SeedAsync(TestContext.Current.CancellationToken));

        Assert.Contains($"Permission '{TasksPermissions.Read}' must be Permissions.Users.<Action>", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(database, "SELECT count(*) FROM auth.\"AspNetRoles\""));
        Assert.Equal(0, await CountAsync(database, "SELECT count(*) FROM auth.\"AspNetRoleClaims\""));

        await new RoleSeeder(catalog, local).SeedAsync(TestContext.Current.CancellationToken);
        Assert.Equal(AppRoles.GetAll().Count, await CountAsync(database, "SELECT count(*) FROM auth.\"AspNetRoles\""));
    }

    private async Task<string> RegisterWithOnlyRoleAsync(string role)
    {
        string name = TestAccounts.UniqueName(role.ToLowerInvariant());
        TestSession session = new(_fixture.CreateClient());
        await session.RegisterAsync(name);
        if (role != AppRoles.User)
        {
            await _fixture.SetRoleAsync(name, role, member: true);
            await _fixture.SetRoleAsync(name, AppRoles.User, member: false);
        }

        return session.AuthId;
    }

    private static async Task DeleteRolesAsync(string database)
    {
        await using NpgsqlConnection connection = await TestDatabases.OpenAsync(database);
        await using NpgsqlCommand delete = new("DELETE FROM auth.\"AspNetRoleClaims\"; DELETE FROM auth.\"AspNetRoles\";", connection);
        await delete.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<long> CountAsync(string database, string sql)
    {
        await using NpgsqlConnection connection = await TestDatabases.OpenAsync(database);
        await using NpgsqlCommand count = new(sql, connection);
        return (long)(await count.ExecuteScalarAsync(TestContext.Current.CancellationToken))!;
    }

    private async Task<string[]> SessionPermissionsAsync(string authId)
    {
        Guid session = await SessionIdAsync(authId);
        using HttpClient api = _fixture.CreateClient();
        using HttpResponseMessage response = await api.PostAsJsonAsync(
            "internal/v1/session-checks",
            new { userId = authId, sessionId = session },
            TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return [.. body.RootElement.GetProperty("permissions").EnumerateArray().Select(permission => permission.GetString()!)];
    }

    private async Task<Guid> SessionIdAsync(string authId)
    {
        using IServiceScope scope = _fixture.Services.CreateScope();
        PlatformDbContext db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        return await db.Database
            .SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM auth.\"Sessions\" WHERE \"UserId\" = {authId}")
            .SingleAsync(TestContext.Current.CancellationToken);
    }
}
