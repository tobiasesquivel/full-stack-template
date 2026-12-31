namespace TemplateApp.Tests.Support;

internal static class RepositoryRoot
{
    public static string Path { get; } = Find();

    private static string Find()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(directory.FullName, "TemplateApp.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException("TemplateApp.slnx not found above the test output.");
    }
}
