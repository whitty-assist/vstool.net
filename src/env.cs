// SPDX-License-Identifier: GPL-3.0-or-later
// (C) Copyright 2025-2026 Greg Whiteley
using EnvDTE;
using EnvDTE80;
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
    void Attach(string query = "", string type="Native", bool dryRun = false);
};

[SupportedOSPlatform("windows")]
abstract class DTE : Solution
{
    internal abstract EnvDTE.Debugger Debugger();
    internal abstract EnvDTE.SolutionBuild SolutionBuild();
    internal abstract EnvDTE.Commands Commands();
    internal abstract EnvDTE80.ToolWindows ToolWindows();
    internal abstract void ExecuteCommand(string Name, string Args="");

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

    internal override EnvDTE.Debugger Debugger()
    {
        return m_sln.DTE.Debugger;
    }

    internal override ToolWindows ToolWindows()
    {
        var dte2 = (EnvDTE80.DTE2)m_sln.DTE;
        return dte2.ToolWindows;
    }

    internal override EnvDTE.Commands Commands()
    {
        return m_sln.DTE.Commands;
    }

    internal override void ExecuteCommand(string Name, string Args)
    {
        m_sln.DTE.ExecuteCommand(Name, Args);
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

    internal override EnvDTE.Debugger Debugger()
    {
        return m_sln.DTE.Debugger;
    }

    internal override ToolWindows ToolWindows()
    {
        return m_sln.ToolWindows;
    }

    internal override void ExecuteCommand(string Name, string Args)
    {
        m_sln.DTE.ExecuteCommand(Name, Args);
    }

    internal override EnvDTE.Commands Commands()
    {
        return m_sln.DTE.Commands;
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

    public void Attach(string query = "", string type="Native", bool dryRun = false)
        => m_solution.Attach(query: query, type: type, dryRun: dryRun);

    private string m_path;
    private Solution m_solution;
}
