using System;
using System.Collections.Generic;
using SeaPowerKeel.Discovery;

namespace SeaPowerKeel.Tests;

// Small builders for plugins and mod folders, so a test reads as the situation it sets up.
internal static class Fakes
{
    public static ModFolder Folder(string name, int order = 0, bool enabled = true) =>
        new() { Name = name, Path = @"C:\mods\" + name, Order = order, Enabled = enabled };

    public static PluginEntry Plugin(string guid, int order = 0, string version = "1.0", PluginKind kind = PluginKind.BepInEx,
                                     ModFolder folder = null) =>
        new()
        {
            Guid = guid,
            Name = guid,
            Order = order,
            Version = new Version(version),
            Kind = kind,
            Folder = folder ?? Folder(guid + "-folder", order),
        };

    public static PluginEntry Needs(this PluginEntry p, string guid, string min = null, string max = null, bool hard = true)
    {
        p.Dependencies.Add(new Dependency { Guid = guid, Min = min == null ? null : new Version(min), Max = max == null ? null : new Version(max), Hard = hard });
        return p;
    }

    public static HashSet<string> None() => new();
}
