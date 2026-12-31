using Microsoft.Extensions.Options;
using TemplateApp.Infrastructure.Http.Remote;
using Xunit;

namespace TemplateApp.Tests.Remote;

public sealed class RemoteServiceOptionsTests
{
    private const string Service = "Billing";

    [Fact]
    public void TheDefaults_WithAnAddress_AreValid() =>
        Assert.True(Validate(Valid()).Succeeded);

    [Theory]
    [InlineData(null)]
    [InlineData("billing:8080")]
    [InlineData("ftp://billing/")]
    public void AnAddressThatIsNotHttp_NamesTheSetting(string? address)
    {
        RemoteServiceOptions options = Valid();
        options.BaseAddress = address is null ? null : new Uri(address, UriKind.RelativeOrAbsolute);

        Assert.Contains("Services:Billing:BaseAddress must be an absolute http or https URL.", Validate(options).Failures!);
    }

    [Theory]
    [InlineData("00:01:00", "00:00:05", "00:00:00.200", 10, "Services:Billing:Timeout must be between 10 ms and 15 seconds.")]
    [InlineData("00:00:00.005", "00:00:05", "00:00:00.200", 10, "Services:Billing:Timeout must be between 10 ms and 15 seconds.")]
    [InlineData("00:00:02", "00:00:01", "00:00:00.200", 10, "Services:Billing:TotalTimeout must be greater than Timeout and at most 30 seconds.")]
    [InlineData("00:00:02", "00:00:05", "2.00:00:00", 10, "Services:Billing:RetryDelay must be greater than zero and shorter than TotalTimeout.")]
    [InlineData("00:00:02", "00:00:05", "00:00:00.200", 1, "Services:Billing:BreakerMinimumThroughput must be at least 2.")]
    public void AnInvalidLimit_NamesTheSetting(string timeout, string total, string delay, int throughput, string expected)
    {
        RemoteServiceOptions options = Valid();
        options.Timeout = TimeSpan.Parse(timeout, System.Globalization.CultureInfo.InvariantCulture);
        options.TotalTimeout = TimeSpan.Parse(total, System.Globalization.CultureInfo.InvariantCulture);
        options.RetryDelay = TimeSpan.Parse(delay, System.Globalization.CultureInfo.InvariantCulture);
        options.BreakerMinimumThroughput = throughput;

        Assert.Contains(expected, Validate(options).Failures!);
    }

    private static RemoteServiceOptions Valid() => new() { BaseAddress = new Uri("http://billing/") };

    private static ValidateOptionsResult Validate(RemoteServiceOptions options) =>
        new RemoteServiceOptionsValidator().Validate(Service, options);
}
