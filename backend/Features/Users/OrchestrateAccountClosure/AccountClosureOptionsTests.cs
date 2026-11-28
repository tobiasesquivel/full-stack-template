using Xunit;

namespace TemplateApp.Features.Users.OrchestrateAccountClosure;

public sealed class AccountClosureOptionsTests
{
    [Theory]
    [InlineData(new string[0], true)]
    [InlineData(new[] { "Tasks" }, true)]
    [InlineData(new[] { "Tasks", "Probe" }, true)]
    [InlineData(new[] { "tasks" }, false)]
    [InlineData(new[] { "" }, false)]
    [InlineData(new[] { "Tasks", "Tasks" }, false)]
    public void RemoteParticipants_AreDistinctFeatureNames(string[] participants, bool valid) =>
        Assert.Equal(valid, new AccountClosureOptionsValidator().Validate(null, new AccountClosureOptions { RemoteParticipants = participants }).Succeeded);
}
