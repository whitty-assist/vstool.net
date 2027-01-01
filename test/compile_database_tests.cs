namespace VsTool.Unittests;

[TestClass]
public sealed class CompileDatabaseTests : IDisposable
{
    private readonly string m_dir = Directory.CreateTempSubdirectory("vstool-test-").FullName;
    private static readonly DateTime Old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public void Dispose() => Directory.Delete(m_dir, true);

    private string Write(string name, string content, int minutes = 0)
    {
        var path = Path.Combine(m_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, Old.AddMinutes(minutes));
        return path;
    }

    private string Solution()
    {
        Write(Path.Combine("sub", "a.vcxproj"), "<Project />");
        return Write("test.sln",
            "Project(\"{8BC9CEB8}\") = \"a\", \"sub\\a.vcxproj\", \"{1111}\"\r\nEndProject\r\n" +
            "Project(\"{2150E333}\") = \"folder\", \"folder\", \"{2222}\"\r\nEndProject\r\n");
    }

    private void Database(string content = "[{\"file\": \"a.cpp\"}]") => Write("compile_commands.json", content, 10);

    [TestMethod]
    public void MissingDatabaseIsStale()
    {
        StringAssert.Contains(CompileDatabase.StaleReason(Solution()), "does not exist", StringComparison.Ordinal);
    }

    [TestMethod]
    public void NewerDatabaseIsUpToDate()
    {
        var solution = Solution();
        Database();
        Assert.IsNull(CompileDatabase.StaleReason(solution));
    }

    [TestMethod]
    public void ChangedProjectIsStale()
    {
        var solution = Solution();
        Database();
        Write(Path.Combine("sub", "a.vcxproj"), "<Project />", 20);
        StringAssert.Contains(CompileDatabase.StaleReason(solution), "a.vcxproj' has changed", StringComparison.Ordinal);
    }

    [TestMethod]
    public void MissingProjectIsStale()
    {
        var solution = Solution();
        Database();
        File.Delete(Path.Combine(m_dir, "sub", "a.vcxproj"));
        StringAssert.Contains(CompileDatabase.StaleReason(solution), "is missing", StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow("[")]
    [DataRow("[\r\n]")]
    public void TruncatedOrEmptyDatabaseIsStale(string content)
    {
        var solution = Solution();
        Database(content);
        StringAssert.Contains(CompileDatabase.StaleReason(solution), "incomplete or empty", StringComparison.Ordinal);
    }

    private static void Wait(string database, DateTime previousWrite) =>
        CompileDatabase.WaitForExport(database, previousWrite, TimeSpan.FromSeconds(2), TimeSpan.FromMilliseconds(20));

    [TestMethod]
    public void WaitsForExportToFinishWithoutBlockingIt()
    {
        var database = Write("compile_commands.json", "[{}]");
        var export = new Thread(() =>
        {
            using var writer = new StreamWriter(database, false, System.Text.Encoding.UTF8);
            writer.Write("[");
            writer.Flush();
            Thread.Sleep(200);
            writer.Write("{}]");
        });
        export.Start();

        Wait(database, Old);
        Assert.IsTrue(export.Join(TimeSpan.FromSeconds(5)));
        Assert.IsTrue(File.ReadAllText(database).EndsWith(']'));
    }

    [TestMethod]
    public void WaitIgnoresTheOldDatabase()
    {
        var database = Write("compile_commands.json", "[{}]");
        Assert.ThrowsException<TimeoutException>(() => Wait(database, Old));
    }

    [TestMethod]
    public void WaitFailsOnAnEmptyExport()
    {
        var database = Write("compile_commands.json", "[\r\n]", 10);
        Assert.ThrowsException<InvalidDataException>(() => Wait(database, Old));
    }

    [TestMethod]
    public void ReadsSlnxProjects()
    {
        var solution = Write("test.slnx", "<Solution><Folder Name=\"/f/\"><Project Path=\"sub/a.vcxproj\" /></Folder></Solution>");
        Assert.AreEqual(Path.Combine(m_dir, "sub", "a.vcxproj"), CompileDatabase.Projects(solution).Single());
    }
}
