// SPDX-License-Identifier: GPL-3.0-or-later
// (C) Copyright 2026 Greg Whiteley

using System.Text.Json;

namespace VsTool;

// Records when Visual Studio was last known to be up to date with the solution
// and each project, so that "nothing changed" can be decided from files alone
internal sealed class ReloadState
{
    private readonly string m_solution;
    private readonly string m_path;
    private readonly Dictionary<string, DateTime> m_current;

    private ReloadState(string solution, string path, Dictionary<string, DateTime> current)
    {
        m_solution = solution;
        m_path = path;
        m_current = new Dictionary<string, DateTime>(current, StringComparer.OrdinalIgnoreCase);
    }

    public static ReloadState Load(string solutionPath)
    {
        var solution = Path.GetFullPath(solutionPath);
        if (!File.Exists(solution))
        {
            throw new FileNotFoundException($"Solution '{solution}' not found", solution);
        }

        var path = Path.Combine(Path.GetDirectoryName(solution) ?? "", ".vs",
                                $"vstool-{Path.GetFileName(solution)}.json");
        Dictionary<string, DateTime>? current = null;
        if (File.Exists(path))
        {
            try
            {
                current = JsonSerializer.Deserialize<Dictionary<string, DateTime>>(File.ReadAllText(path));
            }
            catch (JsonException)
            {
                // Start again - at worst something is reloaded needlessly
            }
        }
        return new ReloadState(solution, path, current ?? new Dictionary<string, DateTime>());
    }

    public string Solution => m_solution;

    // The solution followed by its projects
    public IEnumerable<string> Files() => CompileDatabase.Projects(m_solution).Where(File.Exists).Prepend(m_solution);

    // Files written since Visual Studio was last known to be current with them
    public IReadOnlyList<string> Changed() =>
        Files().Where(f => !m_current.TryGetValue(f, out var since) || File.GetLastWriteTimeUtc(f) > since).ToList();

    // Reloading projects one at a time is slow, so past this many it is better
    // to reload the whole solution
    private const int MaxProjects = 10;
    private const int MaxPercent = 20;

    public bool ShouldReloadSolution(IReadOnlyCollection<string> stale)
    {
        if (stale.Contains(m_solution, StringComparer.OrdinalIgnoreCase))
            return true;

        // A single project is always reloaded alone, however small the solution
        var total = Files().Count() - 1;
        return stale.Count > 1 && (stale.Count > MaxProjects || stale.Count * 100 > total * MaxPercent);
    }

    public void MarkCurrent(string file, DateTime asOf) => m_current[file] = asOf;

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(m_path)!);
        File.WriteAllText(m_path, JsonSerializer.Serialize(m_current));
    }
}
