using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using TemplateApp.Infrastructure.Persistence;
using TemplateApp.Tests.Support.Contexts;
using TemplateApp.Tests.Support.Hosts;
using TemplateApp.Tests.Support.Rows;
using Xunit;

namespace TemplateApp.Tests.Persistence;

public sealed class RegisteredContextTests : IAsyncDisposable
{
    private readonly string _server;
    private IsolatedApi? _api;

    public RegisteredContextTests(PostgresFixture postgres)
    {
        _server = postgres.ConnectionString;
    }

    [Fact]
    public async Task ARegisteredContext_JoinsTheSearchPath_DrainsItsOutbox_AndCountsItsRowsByOwner()
    {
        _api = await IsolatedApi.StartAsync(_server, ProbeDbContext.Register);
        CancellationToken ct = TestContext.Current.CancellationToken;
        string holder = Guid.NewGuid().ToString();
        await using (AsyncServiceScope scope = _api.Services.CreateAsyncScope())
        {
            ProbeDbContext probe = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
            await probe.GetService<IRelationalDatabaseCreator>().CreateTablesAsync(ct);
            probe.Items.AddRange(ProbeItem.Create(holder), ProbeItem.Create(holder), ProbeItem.Create(Guid.NewGuid().ToString()));
            await probe.SaveChangesAsync(ct);
        }

        Assert.Equal("public,auth,platform,probe,projects,tasks,users", await SearchPathAsync(_api.Services));
        Assert.Equal(2, (await _api.Services.OwnedRowsAsync(holder))["probe.ProbeItems"]);
        Assert.Equal(3, await _api.Services.CountAsync($"""SELECT count(*) AS "Value" FROM probe."OutboxMessages" WHERE "ProcessedAt" IS NULL"""));

        await PostponeOneMessageAsync(_api.Clock.GetUtcNow().AddDays(1));
        await _api.PublishOutboxAsync<ProbeDbContext>();
        Assert.Equal(1, await _api.UndeliveredAsync());

        await PostponeOneMessageAsync(null);
        await _api.DrainAsync();

        Assert.Equal(0, await _api.Services.CountAsync($"""SELECT count(*) AS "Value" FROM probe."OutboxMessages" WHERE "ProcessedAt" IS NULL"""));
        Assert.Equal(3, await _api.Services.CountAsync($"""SELECT count(*) AS "Value" FROM probe."OutboxMessages" WHERE "ProcessedAt" IS NOT NULL"""));
    }

    private async Task PostponeOneMessageAsync(DateTimeOffset? until)
    {
        await using AsyncServiceScope scope = _api!.Services.CreateAsyncScope();
        ProbeDbContext probe = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        await probe.Database.ExecuteSqlAsync(
            $"""UPDATE probe."OutboxMessages" SET "NextAttemptAt" = {until} WHERE "Id" = (SELECT min("Id") FROM probe."OutboxMessages")""",
            TestContext.Current.CancellationToken);
    }

    private static async Task<string> SearchPathAsync(IServiceProvider host)
    {
        using IServiceScope scope = host.CreateScope();
        PlatformDbContext platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        return await platform.Database.SqlQuery<string>($"SELECT current_setting('search_path') AS \"Value\"").SingleAsync();
    }

    public ValueTask DisposeAsync()
    {
        _api?.Dispose();
        return ValueTask.CompletedTask;
    }
}
