A .NET port of my old [vstool ruby](https://github.com/whitty/vstool/) command-line helper.

## compile_commands

Exports `compile_commands.json` next to the solution, using the Clang Power
Tools extension in the running Visual Studio.

    vstool.net compile_commands --if-required build/project.sln

With `--if-required` it only exports when the database is missing, empty or
truncated, or when the solution or one of its projects is newer. It does not run
CMake, so regenerate the projects first, for example with
`cmake --build build --target ZERO_CHECK`.

The export carries on in Visual Studio after the command returns. Add `--wait`
to block until it has finished, failing after `--timeout` seconds (default 600).

## reload (experimental)

    vstool.net reload --if-required build/project.sln

Reloads, in the running Visual Studio, each project whose file has been written
since Visual Studio started or since this command last reloaded it. The whole
solution is closed and reopened instead if the solution file has changed, or if
more than one project has changed and that is over 10 projects or 20% of them. Use
`--dry-run` to see what it would do, or give a project name in place of
`--if-required` to reload just that one. What has been reloaded is recorded
under the `.vs` directory next to the solution.

Lots of TODO's

 * Check for [running objects](https://github.com/whitty/win32olerot/)
   to avoid duplicate sessions
 * add 'connect to process' support
   --engine
 * add 'breakpoint setting' support
 * add project build
   --configuration
 * set configuration
 * Make sure 'wait' mode doesn't hang
 * Add restart to failure

This was originally going to be a powershell DLL - now its a
command-line program, maybe that will change again.
