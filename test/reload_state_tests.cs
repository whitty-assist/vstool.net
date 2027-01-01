namespace VsTool.Unittests;

[TestClass]
public sealed class ReloadStateTests : IDisposable
{
    private readonly string m_dir = Directory.CreateTempSubdirectory("vstool-test-").FullName;

    public void Dispose() => Directory.Delete(m_dir, true);

    private string Project => Path.Combine(m_dir, "a.vcxproj");

    private string Solution()
    {
        File.WriteAllText(Project, "<Project />");
        var solution = Path.Combine(m_dir, "test.sln");
        File.WriteAllText(solution, "Project(\"{8BC9CEB8}\") = \"a\", \"a.vcxproj\", \"{1111}\"\r\nEndProject\r\n");
        return solution;
    }

    private static void SaveAllCurrent(string solution)
    {
        var state = ReloadState.Load(solution);
        var now = DateTime.UtcNow.AddMinutes(1);
        foreach (var file in state.Files())
        {
            state.MarkCurrent(file, now);
        }
        state.Save();
    }

    [TestMethod]
    public void EverythingIsChangedAtFirst()
    {
        Assert.AreEqual(2, ReloadState.Load(Solution()).Changed().Count);
    }

    [TestMethod]
    public void NothingIsChangedOnceMarked()
    {
        var solution = Solution();
        SaveAllCurrent(solution);
        Assert.AreEqual(0, ReloadState.Load(solution).Changed().Count);
    }

    [TestMethod]
    public void OnlyTheRewrittenProjectIsChanged()
    {
        var solution = Solution();
        SaveAllCurrent(solution);
        File.SetLastWriteTimeUtc(Project, DateTime.UtcNow.AddMinutes(2));
        Assert.AreEqual(Project, ReloadState.Load(solution).Changed().Single());
    }

    [TestMethod]
    [DataRow(100, 1, false)]
    [DataRow(100, 10, false)]
    [DataRow(100, 11, true)]
    [DataRow(20, 4, false)]
    [DataRow(20, 5, true)]
    [DataRow(3, 1, false)]
    public void ManyStaleProjectsReloadTheSolution(int total, int stale, bool expected)
    {
        var solution = Path.Combine(m_dir, "many.sln");
        var names = Enumerable.Range(0, total).Select(i => $"p{i}.vcxproj").ToList();
        File.WriteAllLines(solution, names.Select(n => $"Project(\"{{8BC9CEB8}}\") = \"p\", \"{n}\", \"{{1}}\""));
        var paths = names.Select(n => Path.Combine(m_dir, n)).ToList();
        paths.ForEach(p => File.WriteAllText(p, "<Project />"));

        Assert.AreEqual(expected, ReloadState.Load(solution).ShouldReloadSolution(paths.Take(stale).ToList()));
    }

    [TestMethod]
    public void CorruptStateStartsAgain()
    {
        var solution = Solution();
        SaveAllCurrent(solution);
        File.WriteAllText(Path.Combine(m_dir, ".vs", "vstool-test.sln.json"), "{");
        Assert.AreEqual(2, ReloadState.Load(solution).Changed().Count);
    }
}
