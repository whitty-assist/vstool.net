// SPDX-License-Identifier: GPL-3.0-or-later
// (C) Copyright 2025-2026 Greg Whiteley

using System.CommandLine;

sealed internal class Program
{
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA1031:catch a more specific allowed exception type, or rethrow the exception", Justification = "We're just squashing it for the CLI.")]
    private static Task<int> WithEnv(string solution, Func<VsTool.Env, int> fn)
    {
        try
        {
            var env = new VsTool.Env(solution);
            return Task.FromResult(fn(env));
        }
        catch (Exception e)
        {
            Console.WriteLine($"Failure: {e.Message}");
        }
        return Task.FromResult(1);
    }

    private static Task<int> WithEnv(string solution, Action<VsTool.Env> fn)
    {
        return WithEnv(solution, (env) => {
            fn(env);
            return 0;
        });
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA1031:catch a more specific allowed exception type, or rethrow the exception", Justification = "If in doubt, generate.")]
    private static bool IsUpToDate(string solution)
    {
        try
        {
            var reason = VsTool.CompileDatabase.StaleReason(solution);
            if (reason is null)
                return true;
            Console.WriteLine($"Out of date: {reason}");
        }
        catch (Exception e)
        {
            Console.WriteLine($"Unable to check compile_commands.json: {e.Message}");
        }
        return false;
    }

    private static void GenerateAndWait(VsTool.Env env, string solution, TimeSpan timeout)
    {
        var database = VsTool.CompileDatabase.PathFor(solution);
        var previousWrite = File.GetLastWriteTimeUtc(database);
        var started = DateTime.UtcNow;

        env.GenerateCompileCommands();
        VsTool.CompileDatabase.WaitForExport(database, previousWrite, timeout, TimeSpan.FromMilliseconds(500));

        // Date the database from the start of the export, so that a project
        // changed while it ran is seen as newer by --if-required
        File.SetLastWriteTimeUtc(database, started);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA1031:catch a more specific allowed exception type, or rethrow the exception", Justification = "We're just squashing it for the CLI.")]
    private static Task<int> ReloadIfRequired(string solution, bool dryRun)
    {
        try
        {
            // Checked before connecting to Visual Studio, to be quick when there's nothing to do
            var state = VsTool.ReloadState.Load(solution);
            if (state.Changed().Count == 0)
            {
                Console.WriteLine("Nothing to reload.");
                return Task.FromResult(0);
            }
            return WithEnv(solution, (env) => env.ReloadChanged(state, dryRun));
        }
        catch (Exception e)
        {
            Console.WriteLine($"Failure: {e.Message}");
        }
        return Task.FromResult(1);
    }

    private static int Main(string[] args)
    {
        var waitFlag = new Option<bool>(
            name: "--wait",
            description: "Wait for completion.");

        var dryRunFlag = new Option<bool>(
            name: "--dry-run",
            description: "Don't actually proceed, just print.");

        var solutionArgument = new Argument<string>(
            name: "solution",
            description: "Path to solution.");

        var rootCommand = new RootCommand("Command line helper for Visual Studio");

        ////////////////////////////////////////////////////////////////////////
        var buildCommand = new Command("build", "Start build of current configuration.")
        {
            waitFlag
        };
        buildCommand.AddArgument(solutionArgument);
        rootCommand.AddCommand(buildCommand);

        buildCommand.SetHandler((solution, wait) => {
            return WithEnv(solution, (env) => {
                env.Build(wait);
                if (wait)
                    Console.WriteLine($"Built {solution}");
                else
                    Console.WriteLine($"Sent build to {solution}");
            });
        }, solutionArgument, waitFlag);

        ////////////////////////////////////////////////////////////////////////
        var goCommand = new Command("go", "Start or continue the debugger.")
        {
            waitFlag
        };
        goCommand.AddArgument(solutionArgument);
        rootCommand.AddCommand(goCommand);

        goCommand.SetHandler((solution, wait) => {
            return WithEnv(solution, (env) => {
                env.Go(wait);
                if (wait)
                    Console.WriteLine($"Started {solution}");
                else
                    Console.WriteLine($"Sent go to {solution}");
            });
        }, solutionArgument, waitFlag);

        ////////////////////////////////////////////////////////////////////////
        var stopCommand = new Command("stop", "Stop the process running under the debugger.")
        {
            waitFlag
        };
        stopCommand.AddArgument(solutionArgument);
        rootCommand.AddCommand(stopCommand);

        stopCommand.SetHandler((solution, wait) => {
            return WithEnv(solution, (env) => {
                env.Stop(wait);
                if (wait)
                    Console.WriteLine($"Stopped {solution}");
                else
                    Console.WriteLine($"Sent stop to {solution}");
            });
        }, solutionArgument, waitFlag);

        ////////////////////////////////////////////////////////////////////////
        var ifRequiredFlag = new Option<bool>(
            name: "--if-required",
            description: "Only generate if the solution or a project is newer than compile_commands.json.");

        var timeoutOption = new Option<uint>(
            name: "--timeout",
            description: "Seconds to wait for the export, with --wait.",
            getDefaultValue: () => 600);

        var compileCommandsCommand = new Command("compile_commands", "Generate the compile_commands.json.")
        {
            ifRequiredFlag,
            waitFlag,
            timeoutOption
        };
        compileCommandsCommand.AddArgument(solutionArgument);
        rootCommand.AddCommand(compileCommandsCommand);

        compileCommandsCommand.SetHandler((solution, ifRequired, wait, timeout) => {
            // Checked before connecting to Visual Studio, to be quick when there's nothing to do
            if (ifRequired && IsUpToDate(solution))
            {
                Console.WriteLine("compile_commands.json is up to date.");
                return Task.FromResult(0);
            }
            return WithEnv(solution, (env) => {
                if (wait)
                {
                    GenerateAndWait(env, solution, TimeSpan.FromSeconds(timeout));
                    Console.WriteLine($"Generated compile_commands.json for {solution}");
                }
                else
                {
                    env.GenerateCompileCommands();
                    Console.WriteLine($"Sent generate to {solution}");
                }
            });
        }, solutionArgument, ifRequiredFlag, waitFlag, timeoutOption);

        ////////////////////////////////////////////////////////////////////////
        var reloadIfRequiredFlag = new Option<bool>(
            name: "--if-required",
            description: "Reload whatever has changed since Visual Studio loaded it.");

        var reloadCommand = new Command("reload", "Experimental: reload a project, or whatever has changed.")
        {
            dryRunFlag,
            reloadIfRequiredFlag
        };
        reloadCommand.AddArgument(solutionArgument);

        var projectArgument = new Argument<string>(
            name: "project",
            description: "Name of the project, as shown in Solution Explorer. Not used with --if-required.",
            getDefaultValue: () => string.Empty);
        reloadCommand.AddArgument(projectArgument);
        rootCommand.AddCommand(reloadCommand);

        reloadCommand.SetHandler((solution, project, dryRun, ifRequired) => {
            if (ifRequired != string.IsNullOrEmpty(project))
            {
                Console.WriteLine("Failure: give either a project name or --if-required");
                return Task.FromResult(1);
            }
            if (ifRequired)
            {
                return ReloadIfRequired(solution, dryRun);
            }
            return WithEnv(solution, (env) => {
                env.Reload(project, dryRun);
                if (!dryRun)
                    Console.WriteLine($"Reloaded {project}");
            });
        }, solutionArgument, projectArgument, dryRunFlag, reloadIfRequiredFlag);

        ////////////////////////////////////////////////////////////////////////
        var listCommandsCommand = new Command("list_commands", "list commands.")
        {
        };
        listCommandsCommand.AddArgument(solutionArgument);

        var commandQueryArgument = new Argument<string>(
            name: "query",
            description: "optional query to filter listed arguments",
            getDefaultValue: () => string.Empty);
        listCommandsCommand.AddArgument(commandQueryArgument);

        rootCommand.AddCommand(listCommandsCommand);

        listCommandsCommand.SetHandler((solution, query) => {
            return WithEnv(solution, (env) => {
                env.ListCommands(query);
            });
        }, solutionArgument, commandQueryArgument);


        ////////////////////////////////////////////////////////////////////////
        var attachCommand = new Command("attach", "Attach debugger to running process.")
        {
            dryRunFlag
        };
        attachCommand.AddArgument(solutionArgument);

        var processQueryArgument = new Argument<string>(
            name: "process",
            description: "query to find required process",
            getDefaultValue: () => string.Empty);
        attachCommand.AddArgument(processQueryArgument);

        var processTypeQueryArgument = new Argument<string>(
            name: "type",
            description: "optional process type to filter on - eg \"Native\"",
            getDefaultValue: () => "Native");
        attachCommand.AddArgument(processTypeQueryArgument);

        rootCommand.AddCommand(attachCommand);

        attachCommand.SetHandler((solution, query, type, dryRun) => {
            return WithEnv(solution, (env) => {
                env.Attach(query, type, dryRun);
            });
        }, solutionArgument, processQueryArgument, processTypeQueryArgument, dryRunFlag);

        ////////////////////////////////////////////////////////////////////////
        return rootCommand.Invoke(args);
    }
}
