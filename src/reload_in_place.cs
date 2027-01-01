// SPDX-License-Identifier: GPL-3.0-or-later
// (C) Copyright 2026 Greg Whiteley

using Microsoft.VisualStudio.Shell.Interop;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace VsTool;

// Experimental: ask a project to reload itself, without unloading it. Uses the
// interfaces that extensions use inside Visual Studio, so each step is reported
// to show which of them work from another process.
[SupportedOSPlatform("windows")]
internal static class InPlaceReload
{
    private const uint ItemIdRoot = 0xFFFFFFFE; // VSITEMID_ROOT

    public static void Run(EnvDTE.DTE dte, string uniqueName, bool dryRun)
    {
        var solution = GetService<IVsSolution>(dte, typeof(SVsSolution));
        Console.WriteLine("Got IVsSolution");

        Marshal.ThrowExceptionForHR(solution.GetProjectOfUniqueName(uniqueName, out var hierarchy));
        Console.WriteLine($"Got the hierarchy for {uniqueName}");

        if (hierarchy is not IVsPersistHierarchyItem2 item)
        {
            throw new InvalidOperationException("The project does not provide IVsPersistHierarchyItem2");
        }

        Marshal.ThrowExceptionForHR(item.IsItemReloadable(ItemIdRoot, out var reloadable));
        Console.WriteLine($"Reloadable: {reloadable != 0}");

        if (dryRun)
        {
            Console.WriteLine("Dry run - not reloading");
            return;
        }

        Marshal.ThrowExceptionForHR(item.ReloadItem(ItemIdRoot, 0));
        Console.WriteLine($"Reloaded {uniqueName} in place");
    }

    private static T GetService<T>(EnvDTE.DTE dte, Type service) where T : class
    {
        var provider = (Microsoft.VisualStudio.OLE.Interop.IServiceProvider)dte;
        var serviceId = service.GUID;
        var interfaceId = typeof(T).GUID;
        Marshal.ThrowExceptionForHR(provider.QueryService(ref serviceId, ref interfaceId, out var pointer));
        try
        {
            return (T)Marshal.GetObjectForIUnknown(pointer);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }
}
