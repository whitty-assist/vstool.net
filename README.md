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
