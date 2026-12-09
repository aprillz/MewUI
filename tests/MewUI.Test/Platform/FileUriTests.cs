using Aprillz.MewUI.Platform;

namespace MewUI.Test.Platform;

[TestClass]
public sealed class FileUriTests
{
    [TestMethod]
    [DataRow(@"C:\Users\me\file.txt")]
    [DataRow(@"C:\My Files\a#b%c.txt")]
    [DataRow(@"D:\문서\보고서 1.md")]
    [DataRow(@"C:\emoji\😀.png")]
    [DataRow(@"\\server\share\dir\file.txt")]
    public void FromPath_MatchesUriAbsoluteUri(string path)
    {
        Assert.AreEqual(new Uri(path).AbsoluteUri, FileUri.FromPath(path));
    }

    // Uri reads a rooted path as a Unix file path only on Unix, so these cases state the expected string.
    [TestMethod]
    [DataRow("/Users/me/My File.txt", "file:///Users/me/My%20File.txt")]
    [DataRow("/tmp/a+b(1)&c=d;e,f@g~h!i$j'k*l.txt", "file:///tmp/a+b(1)&c=d;e,f@g~h!i$j'k*l.txt")]
    public void FromPath_EncodesUnixPaths(string path, string expected)
    {
        Assert.AreEqual(expected, FileUri.FromPath(path));
    }

    [TestMethod]
    [DataRow("relative\\file.txt")]
    [DataRow("")]
    public void FromPath_ReturnsNullForRelativePaths(string path)
    {
        Assert.IsNull(FileUri.FromPath(path));
    }
}
