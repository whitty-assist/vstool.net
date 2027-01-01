// SPDX-License-Identifier: GPL-3.0-or-later
// (C) Copyright 2026 Greg Whiteley

using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace VsTool;

// Decides whether compile_commands.json needs regenerating, using only
// files on disk so that it is quick and does not need Visual Studio.
internal static class CompileDatabase
{
    private static readonly Regex SlnProject = new(
        "^Project\\(\"[^\"]*\"\\)\\s*=\\s*\"[^\"]*\",\\s*\"(?<path>[^\"]+\\.vcxproj)\"",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string PathFor(string solutionPath)
    {
        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(solutionPath)) ?? "", "compile_commands.json");
    }

    // Returns why the database is out of date, or null if it is up to date
    public static string? StaleReason(string solutionPath)
    {
        var solution = Path.GetFullPath(solutionPath);
        if (!File.Exists(solution))
        {
            throw new FileNotFoundException($"Solution '{solution}' not found", solution);
        }

        var database = PathFor(solution);
        if (!File.Exists(database))
        {
            return $"'{database}' does not exist";
        }

        var generated = File.GetLastWriteTimeUtc(database);
        foreach (var input in Projects(solution).Prepend(solution))
        {
            if (!File.Exists(input))
            {
                return $"'{input}' is missing";
            }
            if (File.GetLastWriteTimeUtc(input) > generated)
            {
                return $"'{input}' has changed";
            }
        }

        // A failed or interrupted export leaves a truncated or empty database
        return HasEntries(database) ? null : $"'{database}' is incomplete or empty";
    }

    internal static IEnumerable<string> Projects(string solutionPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(solutionPath)) ?? "";

        var paths = solutionPath.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase)
            ? XDocument.Load(solutionPath).Descendants("Project")
                  .Select(p => p.Attribute("Path")?.Value ?? "")
                  .Where(p => p.EndsWith(".vcxproj", StringComparison.OrdinalIgnoreCase))
            : SlnProject.Matches(File.ReadAllText(solutionPath))
                  .Select(m => m.Groups["path"].Value);

        return paths.Select(p => Path.GetFullPath(p.Replace('\\', Path.DirectorySeparatorChar), directory));
    }

    private static bool HasEntries(string database)
    {
        try
        {
            using var stream = File.OpenRead(database);
            using var json = JsonDocument.Parse(stream);
            return json.RootElement.ValueKind == JsonValueKind.Array && json.RootElement.GetArrayLength() > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
