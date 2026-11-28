using TemplateApp.Tests.Support.Hosts;
using Xunit;

namespace TemplateApp.Tests.Messaging;

public sealed class RetiredBindingsTests : IAsyncDisposable
{
    private readonly string _server;
    private readonly RabbitMqFixture _rabbit;
    private readonly List<IsolatedApi> _apis = [];
    private readonly List<TaskEventsBroker> _brokers = [];

    public RetiredBindingsTests(PostgresFixture postgres, RabbitMqFixture rabbit)
    {
        _server = postgres.ConnectionString;
        _rabbit = rabbit;
    }

    [Fact]
    public async Task TheBindingsEachHostRetiresInItsConfiguration_AreRemovedWhenTheHostStarts()
    {
        IsolatedApi before = await IsolatedApi.StartAsync(_server, _rabbit.Uri);
        TaskEventsBroker broker = await TaskEventsBroker.ConnectAsync(_rabbit, before.Prefix);
        _brokers.Add(broker);
        await broker.BindLegacyAsync("tasks.task-events", "tasks.owner-tasks-held", "auth.account-closures");
        await broker.BindLegacyAsync("tasks.task-events", "tasks.owner-tasks-held", "users.account-closures");
        await broker.BindLegacyAsync("tasks.task-events", "tasks.owner-tasks-released", "users.account-closures");
        await broker.BindLegacyAsync("users.user-events", "users.account-closure-requested", "tasks.account-closures");
        await broker.BindLegacyAsync("auth.account-events", "auth.account-closure-rejected", "tasks.account-closures");
        await broker.BindLegacyAsync("tasks.commands", "tasks.hold-owner-tasks", "tasks.account-closures");
        await broker.BindLegacyAsync("tasks.commands", "tasks.release-owner-tasks", "tasks.account-closures");
        before.Dispose();

        _apis.Add(IsolatedApi.StartOn(before.Database, _rabbit.Uri, before.Prefix));

        string participants = broker.Name("users.closure-participants");
        string authEvents = broker.Name("auth.account-events");
        Assert.Equal([$"{broker.Name("auth.commands")}:auth.decide-account-closure"], await broker.BindingKeysAsync("auth.account-closures"));
        Assert.Equal(
            [$"{authEvents}:auth.account-closure-rejected", $"{authEvents}:auth.account-deleted", $"{participants}:users.owner-data-held", $"{participants}:users.owner-data-released"],
            await broker.BindingKeysAsync("users.account-closures"));
        Assert.Equal(
            [$"{participants}:users.hold-owner-data", $"{participants}:users.release-owner-data"],
            await broker.BindingKeysAsync("tasks.account-closures"));
    }

    public async ValueTask DisposeAsync()
    {
        foreach (TaskEventsBroker broker in _brokers)
            await broker.DisposeAsync();
        foreach (IsolatedApi api in _apis)
            api.Dispose();
    }
}
