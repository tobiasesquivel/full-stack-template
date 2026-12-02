namespace TemplateApp.Tests.Support.Hosts;

public static class ReusedContainers
{
    public const string Label = "templateapp.tests";

    public static bool Enabled { get; } =
        string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"))
        && Environment.GetEnvironmentVariable("TEMPLATEAPP_TEST_FRESH_CONTAINERS") != "1";
}
