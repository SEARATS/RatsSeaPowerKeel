using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System;
using Mono.Cecil;
using SeaPowerKeel.Discovery;

namespace SeaPowerKeel.CompatPacks;

/// <summary>What a scan found besides the plugins: the compat packs the DLLs declare, and the DLLs without a plugin (libraries).</summary>
internal sealed class ScanFindings
{
    public readonly List<CompatPackDecl> CompatPacks = new();
    public readonly List<LibraryDll> Libraries = new();
}

/// <summary>A DLL in a mod folder that has no plugin: other mods find it by name (Runner's library index).</summary>
internal sealed class LibraryDll
{
    public string Path;
    public ModFolder Folder;
    public string AssemblyName;
    public bool NoCompatPack;    // the author opted out of copies (Keel.NoCompatPack)
    public int Order;       // the order of the plugins scanned after it: libraries and plugin DLLs go to a compat pack in one order
}

internal enum CompatPackFallback { Original, Hold }

/// <summary>
/// One <c>Keel.Claim</c> of a compat pack: a published DLL (by SHA-256) the compat pack may replace with an image of its own, the game
/// build it made that image for (the SHA-256 of Seapower-Scripts.dll, or * for any), and what Keel does when it cannot use the image:
/// load the DLL as published (original) or keep it out (hold). Keel reads claims as data and applies them itself.
/// </summary>
internal sealed class CompatPackClaim
{
    public string SourceSha256;
    public string NativeSha256;
    public CompatPackFallback Fallback;

    private static readonly Regex Hex64 = new("^[0-9a-f]{64}$");

    public bool FitsNative(string native) => NativeSha256 == "*" || NativeSha256 == (native ?? "").ToLowerInvariant();

    /// <summary>"&lt;source SHA-256&gt;|native=&lt;SHA-256 or *&gt;|fallback=hold|original"; null, with the reason, for anything else.</summary>
    public static CompatPackClaim Parse(string text, out string why)
    {
        string[] parts = (text ?? "").Split('|').Select(x => x.Trim()).ToArray();
        var claim = new CompatPackClaim { SourceSha256 = parts[0].ToLowerInvariant() };
        string fallback = null;
        foreach (string part in parts.Skip(1))
        {
            int eq = part.IndexOf('=');
            string key = eq < 0 ? part : part.Substring(0, eq).Trim(), value = eq < 0 ? null : part.Substring(eq + 1).Trim().ToLowerInvariant();
            if (key == "native" && claim.NativeSha256 == null)
                claim.NativeSha256 = value;
            else if (key == "fallback" && fallback == null)
                fallback = value;
            else
            {
                why = $"'{part}' is not one native= and one fallback=";
                return null;
            }
        }
        // A short native= would match more than one game build.
        why = !Hex64.IsMatch(claim.SourceSha256) ? "the source is not a full SHA-256 (64 hex digits)"
            : claim.NativeSha256 == null ? "native= is missing"
            : claim.NativeSha256 != "*" && !Hex64.IsMatch(claim.NativeSha256) ? "native= must be the full SHA-256 of Seapower-Scripts.dll (64 hex digits) or *"
            : fallback is not ("hold" or "original") ? "fallback= must be hold or original"
            : null;
        claim.Fallback = fallback == "hold" ? CompatPackFallback.Hold : CompatPackFallback.Original;
        return why == null ? claim : null;
    }
}

/// <summary>
/// A compat pack, declared in its DLL's assembly metadata (no reference to Keel needed):
/// <code>
/// [assembly: AssemblyMetadata("Keel.CompatPack", "MyPack.Compat")]            // public type, public parameterless constructor
/// [assembly: AssemblyMetadata("Keel.CompatPackId", "my.pack.compat")]
/// [assembly: AssemblyMetadata("Keel.CompatPackFailClosed", "true")]             // optional
/// [assembly: AssemblyMetadata("Keel.Claim", "&lt;source SHA-256&gt;|native=&lt;SHA-256|*&gt;|fallback=hold|original")]   // any number
/// </code>
/// </summary>
internal sealed class CompatPackDecl
{
    public const string TypeKey = "Keel.CompatPack", IdKey = "Keel.CompatPackId", FailClosedKey = "Keel.CompatPackFailClosed", ClaimKey = "Keel.Claim";
    /// <summary>Set by a mod's author ("true"): Keel never loads a compat pack's copy of this DLL in its place (keeping it out stays possible).</summary>
    public const string NoCompatPackKey = "Keel.NoCompatPack";

    public static bool OptsOut(AssemblyDefinition assembly) =>
        Metadata(assembly).Any(m => m.key == NoCompatPackKey && (m.value ?? "").Trim().Equals("true", StringComparison.OrdinalIgnoreCase));

    public string Id, TypeName, Dll, Sha256, AssemblyName;
    public Version Version;
    public bool FailClosed;
    public ModFolder Folder;
    public readonly List<CompatPackClaim> Claims = new();

    public string Label => Folder?.Title.Length > 0 ? Folder.Title : Folder?.Label ?? Path.GetFileNameWithoutExtension(Dll);

    private static readonly Regex IdShape = new("^[A-Za-z0-9._-]+$");

    /// <summary>The DLL's compat pack, or null when it declares none (or declares one Keel cannot use: <paramref name="warn"/> says why).</summary>
    public static CompatPackDecl Read(AssemblyDefinition assembly, string dll, ModFolder folder, Action<string> warn)
    {
        List<(string key, string value)> meta = Metadata(assembly).ToList();
        string type = meta.FirstOrDefault(m => m.key == TypeKey).value;
        if (string.IsNullOrWhiteSpace(type))
            return null;
        string id = meta.FirstOrDefault(m => m.key == IdKey).value?.Trim();
        if (string.IsNullOrEmpty(id) || !IdShape.IsMatch(id))
        {
            warn($"{Path.GetFileName(dll)} in {folder?.Label} declares a compat pack without a usable {IdKey} (letters, digits, '.', '_' and '-'): Keel does not run it.");
            return null;
        }
        var decl = new CompatPackDecl
        {
            Id = id, TypeName = type.Trim(), Dll = dll, Folder = folder, Sha256 = FileHash.Sha256(dll),
            AssemblyName = assembly.Name.Name, Version = assembly.Name.Version,
            FailClosed = meta.Any(m => m.key == FailClosedKey && (m.value ?? "").Trim().Equals("true", StringComparison.OrdinalIgnoreCase)),
        };
        foreach ((string _, string value) in meta.Where(m => m.key == ClaimKey))
        {
            CompatPackClaim claim = CompatPackClaim.Parse(value, out string why);
            if (claim != null)
                decl.Claims.Add(claim);
            else
                warn($"{decl.Label}: claim '{value}' refused ({why}).");
        }
        return decl;
    }

    internal static IEnumerable<(string key, string value)> Metadata(AssemblyDefinition assembly) =>
        assembly?.CustomAttributes.Where(a => a.AttributeType.FullName == "System.Reflection.AssemblyMetadataAttribute" && a.ConstructorArguments.Count == 2)
                .Select(a => (a.ConstructorArguments[0].Value as string, a.ConstructorArguments[1].Value as string))
        ?? Enumerable.Empty<(string, string)>();
}
