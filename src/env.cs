// SPDX-License-Identifier: GPL-3.0-or-later
// (C) Copyright 2025-2026 Greg Whiteley
using EnvDTE;
using EnvDTE80;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace VsTool;

// For now these are just direct wrappers of functionality
// the idea is to implement the pieces of larger bits of functionality
// overloaded by supported version
interface Solution
{
    void Build(bool Wait = false);
    void Stop(bool Wait = false);
    void Go(bool Wait = false);

    void GenerateCompileCommands();
    void ListCommands(string Query = "");
    void Reload(string project, bool dryRun = false);
    void ReloadChanged(ReloadState state, bool dryRun = false);
    void Attach(string query = "", string type="Native", bool dryRun = false);
};

[SupportedOSPlatform("windows")]
abstract class DTE : Solution
{
    internal abstract EnvDTE.SolutionBuild SolutionBuild();
    internal abstract EnvDTE.DTE TheDTE();
    internal abstract EnvDTE80.ToolWindows ToolWindows();

    #region DTE Adapters
    internal EnvDTE.Commands Commands()
    {
        return TheDTE().Commands;
    }
    internal EnvDTE.Debugger Debugger()
    {
        return TheDTE().Debugger;
    }
    internal void ExecuteCommand(string Name, string Args = "")
    {
        TheDTE().ExecuteCommand(Name, Args);
    }
    #endregion DTE Adapters

    void Solution.Build(bool wait)
    {
        SolutionBuild().Build(wait);
    }

    void Solution.Stop(bool wait)
    {
        Debugger().Stop(wait);
    }

    void Solution.Go(bool wait)
    {
        Debugger().Go(wait);
    }

    private const string ClangPowerToolsCommand = "ProjectandSolutionContextMenus.Project.ClangPowerTools.ExportCompilationDatabase";

    void Solution.GenerateCompileCommands()
    {
        try
        {
            var _ = Commands().Item(ClangPowerToolsCommand);
        }
        catch (ArgumentException ex)
        {
            throw new ClangPowerToolsNotFoundException("Clang Power Tools command not found. Please ensure Clang Power Tools extension is installed.", ex);
        }

        ToolWindows().SolutionExplorer.UIHierarchyItems.Item(1).Select(vsUISelectionType.vsUISelectionTypeSelect);

        ExecuteCommand(ClangPowerToolsCommand);
    }

    private const string SolutionFolderKind = "{66A26720-8FB5-11D2-AA7E-00C04F688DDE}";

    // Experimental: reload one project by unloading and reloading it
    void Solution.Reload(string project, bool dryRun)
    {
        if (Debugger().CurrentMode != dbgDebugMode.dbgDesignMode)
        {
            throw new InvalidOperationException("Stop the debugger before reloading");
        }

        SelectProject(project);
        if (dryRun)
        {
            Console.WriteLine($"Dry run - selected \"{project}\" but not reloading");
            return;
        }

        // Unloading the startup project loses that setting, so keep it
        var startup = SolutionBuild().StartupProjects as object[];

        ExecuteSelectionCommand("Project.UnloadProject");
        try
        {
            // The tree changes on unload, so find the project again
            SelectProject(project);
            ExecuteSelectionCommand("Project.ReloadProject");
        }
        catch
        {
            Console.WriteLine($"\"{project}\" may be left unloaded - reload it from Solution Explorer");
            throw;
        }

        if (startup is { Length: > 0 })
        {
            // A single project has to be set as a string
            SolutionBuild().StartupProjects = startup.Length == 1 ? startup[0] : startup;
        }
    }

    // Reload whatever has been written since Visual Studio loaded it
    void Solution.ReloadChanged(ReloadState state, bool dryRun)
    {
        // Dated from before checking, so that later writes are seen next time
        var checkedAt = DateTime.UtcNow;
        var started = StartTime();

        var changed = state.Changed();
        var stale = changed.Where(f => File.GetLastWriteTimeUtc(f) > started).ToList();
        if (stale.Count == 0)
        {
            Console.WriteLine("Nothing to reload.");
        }

        var wholeSolution = state.ShouldReloadSolution(stale);
        if (dryRun)
        {
            stale.ForEach(f => Console.WriteLine($"Dry run - changed: {f}"));
            if (stale.Count > 0)
            {
                Console.WriteLine($"Dry run - would reload {(wholeSolution ? "the solution" : "each changed project")}");
            }
            return;
        }

        // The rest were written before Visual Studio started
        foreach (var file in changed.Except(stale))
        {
            state.MarkCurrent(file, checkedAt);
        }
        state.Save();

        if (wholeSolution)
        {
            ReloadSolution(state.Solution);
            foreach (var file in state.Files())
            {
                state.MarkCurrent(file, checkedAt);
            }
            state.Save();
            return;
        }

        foreach (var file in stale)
        {
            var name = ProjectName(file);
            if (name is null)
            {
                Console.WriteLine($"Skipping {file}, it is not loaded");
            }
            else
            {
                ((Solution)this).Reload(name);
                Console.WriteLine($"Reloaded {name}");
            }
            state.MarkCurrent(file, checkedAt);
            state.Save();
        }
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    private DateTime StartTime()
    {
        _ = GetWindowThreadProcessId((IntPtr)TheDTE().MainWindow.HWnd, out var processId);
        using var process = System.Diagnostics.Process.GetProcessById((int)processId);
        return process.StartTime.ToUniversalTime();
    }

    private void ReloadSolution(string path)
    {
        if (Debugger().CurrentMode != dbgDebugMode.dbgDesignMode)
        {
            throw new InvalidOperationException("Stop the debugger before reloading");
        }

        var dte = TheDTE();
        var unsaved = dte.Documents.Cast<EnvDTE.Document>().Where(d => !d.Saved).Select(d => d.Name).ToList();
        if (unsaved.Count > 0)
        {
            throw new InvalidOperationException($"Save these before reloading the solution: {string.Join(", ", unsaved)}");
        }

        var startup = dte.Solution.SolutionBuild.StartupProjects as object[];

        // Without saving, so the regenerated files aren't overwritten
        dte.Solution.Close(false);
        dte.Solution.Open(path);
        Console.WriteLine($"Reloaded {path}");

        if (startup is { Length: > 0 })
        {
            dte.Solution.SolutionBuild.StartupProjects = startup.Length == 1 ? startup[0] : startup;
        }
    }

    private string? ProjectName(string path)
    {
        var root = ToolWindows().SolutionExplorer.UIHierarchyItems.Item(1);
        return FindProject(root, (_, project) => string.Equals(FullName(project), path, StringComparison.OrdinalIgnoreCase))?.Name;
    }

    // Not available for every kind of project, such as unloaded ones
    private static string? FullName(EnvDTE.Project? project)
    {
        try
        {
            return project?.FullName;
        }
        catch (NotImplementedException)
        {
            return null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    // These commands act on the selection in the active window, so report
    // what Visual Studio has selected if one can't be run
    private void ExecuteSelectionCommand(string command)
    {
        if (!Commands().Item(command).IsAvailable)
        {
            var selected = string.Join(", ", ((object[])ToolWindows().SolutionExplorer.SelectedItems)
                .Cast<UIHierarchyItem>().Select(i => $"'{i.Name}'"));
            throw new InvalidOperationException(
                $"{command} is not available. Selected: [{selected}], active window: '{TheDTE().ActiveWindow?.Caption}'");
        }
        ExecuteCommand(command);
    }

    private void SelectProject(string name)
    {
        var explorer = ToolWindows().SolutionExplorer;
        ((Window)explorer.Parent).Activate();
        var root = explorer.UIHierarchyItems.Item(1);
        var item = FindProject(root, (child, _) => string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase)
                                            || child.Name.StartsWith(name + " (", StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"No project named '{name}' in Solution Explorer");
        item.Select(vsUISelectionType.vsUISelectionTypeSelect);
    }

    // Searches solution folders, but not the contents of projects
    private static UIHierarchyItem? FindProject(UIHierarchyItem parent, Func<UIHierarchyItem, EnvDTE.Project?, bool> matches)
    {
        var children = parent.UIHierarchyItems;
        children.Expanded = true;
        foreach (UIHierarchyItem child in children)
        {
            var project = child.Object as EnvDTE.Project ?? (child.Object as EnvDTE.ProjectItem)?.SubProject;
            if (project?.Kind == SolutionFolderKind)
            {
                var found = FindProject(child, matches);
                if (found is not null)
                    return found;
            }
            else if (matches(child, project))
            {
                return child;
            }
        }
        return null;
    }

    void Solution.ListCommands(string Query)
    {
        // Cache commands collection to avoid repeated COM calls
        var commandsCollection = Commands();
        var commandsList = commandsCollection.Cast<EnvDTE.Command>()
            .Where(c => !string.IsNullOrEmpty(c.Name))
            .Where(c => string.IsNullOrEmpty(Query) || c.Name.Contains(Query, System.StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Name)
            .ToList();

        foreach (var commandName in commandsList)
        {
            Console.WriteLine($"{commandName}");
        }
    }

    void Solution.Attach(string query, string type, bool dryRun)
    {
        // Filter processes by query if provided.
        // Then filter by program type if provided.
        var candidates = Debugger().LocalProcesses
            .OfType<EnvDTE.Process>()
            .SelectMany(proc => proc.Programs.OfType<EnvDTE.Program>()
                .Select(prog => new { Process = proc, Program = prog }))
            .Where(item => string.IsNullOrEmpty(query) ||
                   item.Process.Name.Contains(query, System.StringComparison.OrdinalIgnoreCase))
            .Where(item => string.IsNullOrEmpty(type) ||
                   item.Program.Name.StartsWith(type, System.StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (candidates.Count == 0)
        {
            throw new NoMatchingProcessException(query);
        }

        if (candidates.Count == 1)
        {
            var item = candidates[0];
            Console.WriteLine($"Attaching to: \"{item.Process.Name}\" pid={item.Process.ProcessID} type={item.Program.Name}");
            if (!dryRun)
                item.Process.Attach();
            else
                Console.WriteLine("Dry run - not attaching");
            return;
        }

        // Multiple matches - show options to user
        Console.WriteLine($"Found {candidates.Count} matching processes:");
        foreach (var item in candidates)
        {
            Console.WriteLine($"p={item.Process.Name} pid={item.Process.ProcessID} type={item.Program.Name} IsBeingDebugged={item.Program.IsBeingDebugged}");
        }
    }
}

#region Version Interface
[SupportedOSPlatform("windows")]
sealed class DTE100 : DTE
{
    public DTE100(EnvDTE100.Solution4 sln)
    {
        m_sln = sln;
    }

    EnvDTE100.Solution4 m_sln;

    internal override ToolWindows ToolWindows()
    {
        var dte2 = (EnvDTE80.DTE2)m_sln.DTE;
        return dte2.ToolWindows;
    }

    internal override EnvDTE.DTE TheDTE()
    {
        return m_sln.DTE;
    }


    internal override EnvDTE.SolutionBuild SolutionBuild()
    {
        return m_sln.SolutionBuild;
    }
};

[SupportedOSPlatform("windows")]
sealed class DTE80 : DTE
{
    public DTE80(EnvDTE80.DTE2 sln)
    {
        m_sln = sln;
    }

    EnvDTE80.DTE2 m_sln;

    internal override EnvDTE80.ToolWindows ToolWindows()
    {
        return m_sln.ToolWindows;
    }

    internal override EnvDTE.DTE TheDTE()
    {
        return m_sln.DTE;
    }

    internal override EnvDTE.SolutionBuild SolutionBuild()
    {
        return m_sln.Solution.SolutionBuild;
    }
};

#endregion

public sealed class NotRunningException : Exception
{
    public NotRunningException(string path) : base($"'{path}' is not running") {}
    public NotRunningException(string path, Exception inner) : base($"'{path}' is not running", inner) {}
    private NotRunningException() : base() {}
}

public sealed class NoMatchingProcessException : Exception
{
    public NoMatchingProcessException(string query) : base($"No matching processes found for query: '{query}'") {}
    private NoMatchingProcessException() : base("No matching processes found") {}
    public NoMatchingProcessException(string query, Exception inner) : base($"No matching processes found for query: '{query}'", inner) {}
}

public sealed class ClangPowerToolsNotFoundException : Exception
{
    public ClangPowerToolsNotFoundException() : base("Clang Power Tools command not found. Please ensure Clang Power Tools extension is installed.") {}
    private ClangPowerToolsNotFoundException(string message) : base(message) {}
    public ClangPowerToolsNotFoundException(string message, Exception inner) : base(message, inner) {}
}

public class Env
{
#region Ctor & Destructor
    public Env(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        m_path = Path.GetFullPath(path);

        object? p = null;
        if (OperatingSystem.IsWindows())
        {
            if (!ROT.IsRunning(m_path))
            {
                // TODO in admin mode this sometimes fails

                bool running = false;
                foreach (var v in ROT.EachRunning())
                {
                    if (v == m_path)
                    {
                        running = true;
                        break;
                    }
                }

                if (!running)
                    throw new NotRunningException(m_path);
            }

            p = System.Runtime.InteropServices.Marshal.BindToMoniker(m_path);

            if ((EnvDTE100.Solution4?)p is EnvDTE100.Solution4 e100)
            {
                m_solution = new DTE100(e100);
                return;
            }

            if ((EnvDTE80.DTE2?)p is EnvDTE80.DTE2 e80)
            {
                m_solution = new DTE80(e80);
                return;
            }
        }
        throw new TypeLoadException($"Unable to load matching type for solution: {p}");
    }
#endregion

    public void Build(bool Wait = false) => m_solution.Build(Wait);
    public void Stop(bool Wait = false) => m_solution.Stop(Wait);
    public void Go(bool Wait = false) => m_solution.Go(Wait);

    public void GenerateCompileCommands() => m_solution.GenerateCompileCommands();

    public void ListCommands(string Query = "") => m_solution.ListCommands(Query);

    public void Reload(string project, bool dryRun = false) => m_solution.Reload(project, dryRun);

    internal void ReloadChanged(ReloadState state, bool dryRun = false) => m_solution.ReloadChanged(state, dryRun);

    public void Attach(string query = "", string type="Native", bool dryRun = false)
        => m_solution.Attach(query: query, type: type, dryRun: dryRun);

    private string m_path;
    private Solution m_solution;
}
