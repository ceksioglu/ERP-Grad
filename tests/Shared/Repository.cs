namespace Erp.Tests;

/// <summary>Finds files in the repository the tests run from. Linked into every test project.</summary>
internal static class Repository
{
    public static string Root { get; } = FindRoot();

    public static string PathTo(params string[] parts) => Path.Combine([Root, .. parts]);

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ERP-Grad.slnx")))
            {
                return directory.FullName;
            }
        }
        throw new InvalidOperationException("ERP-Grad.slnx not found above " + AppContext.BaseDirectory);
    }
}
