using Everywhere.Server.Tools;

namespace Everywhere.Server.Tests;

public sealed class WorkspacePathPolicyTests
{
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), $"ew-server-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Test]
    public void ResolvePath_WhenSiblingDirectoryPrefix_RejectsEscape()
    {
        var sibling = Path.Combine(Path.GetDirectoryName(_root)!, $"{Path.GetFileName(_root)}-private");
        Directory.CreateDirectory(sibling);
        var secret = Path.Combine(sibling, "secret.txt");
        File.WriteAllText(secret, "secret");

        Assert.Throws<InvalidOperationException>(() =>
            WorkspacePathPolicy.ResolvePath(_root, $"../{Path.GetFileName(sibling)}/secret.txt"));
    }

    [Test]
    public void ResolvePath_WhenSymlinkPointsOutsideWorkspace_RejectsRead()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Ignore("Symbolic link test is Linux-oriented.");
        }

        var outsideDir = Path.Combine(Path.GetTempPath(), $"ew-outside-{Guid.NewGuid():N}");
        Directory.CreateDirectory(outsideDir);
        var outsideFile = Path.Combine(outsideDir, "secret.txt");
        File.WriteAllText(outsideFile, "outside");
        var link = Path.Combine(_root, "escape-link");
        File.CreateSymbolicLink(link, outsideDir);

        Assert.Throws<InvalidOperationException>(() =>
            WorkspacePathPolicy.ResolvePath(_root, "escape-link/secret.txt"));

        Directory.Delete(outsideDir, recursive: true);
    }
}