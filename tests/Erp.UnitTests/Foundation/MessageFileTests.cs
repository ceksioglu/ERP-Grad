using System.Xml.Linq;

namespace Erp.UnitTests.Foundation;

/// <summary>
/// Every message file under src/ has an English (X.resx) and a Turkish (X.tr.resx) version
/// with the same keys and no empty texts. New modules are covered automatically.
/// </summary>
public sealed class MessageFileTests
{
    public static TheoryData<string> EnglishMessageFiles()
    {
        var files = Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "src"), "*.resx", SearchOption.AllDirectories)
            .Where(file => !Path.GetFileNameWithoutExtension(file).Contains('.'))
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
                           && !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Select(file => Path.GetRelativePath(RepositoryRoot(), file))
            .Order();
        return [.. files];
    }

    [Fact]
    public void Shared_messages_exist()
    {
        Assert.Contains(Path.Combine("src", "Erp.Shared", "Resources", "SharedMessages.resx"), EnglishMessageFiles().Select(row => row.Data));
    }

    [Theory]
    [MemberData(nameof(EnglishMessageFiles))]
    public void Turkish_file_has_the_same_keys_and_no_empty_texts(string englishFile)
    {
        var english = Path.Combine(RepositoryRoot(), englishFile);
        var turkish = Path.ChangeExtension(english, ".tr.resx");

        Assert.True(File.Exists(turkish), $"Missing Turkish messages: {Path.GetRelativePath(RepositoryRoot(), turkish)}");
        var englishTexts = Read(english);
        var turkishTexts = Read(turkish);
        Assert.Equal(englishTexts.Keys.Order(), turkishTexts.Keys.Order());
        Assert.All(englishTexts.Concat(turkishTexts), text => Assert.False(string.IsNullOrWhiteSpace(text.Value), $"Empty text for {text.Key}"));
    }

    private static Dictionary<string, string> Read(string file) =>
        XDocument.Load(file).Root!.Elements("data")
            .ToDictionary(data => (string)data.Attribute("name")!, data => (string?)data.Element("value") ?? "");

    private static string RepositoryRoot()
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
