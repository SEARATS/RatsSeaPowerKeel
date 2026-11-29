using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Mono.Cecil;

namespace SeaPowerKeel;

/// <summary>
/// The preparers of one pass of StartPlugins (start-up or a Mods menu reload), before anything of the pass is checked, planned or
/// loaded. A preparer is another mod's code that looks at every DLL of the pass and may keep one out, or hand Keel an image of its own
/// in Keel's cache for a DLL it claimed. Keel runs a preparer only while the player trusts that exact file (TrustedPreparers), and
/// checks every image itself before it uses it: same assembly and plugins as the original, no new references, made for this game
/// build. The contract has only BCL types and is called by reflection, so a preparer needs no reference to Keel
/// (docs/for-mod-authors.md, "Preparers"). Kept apart from Unity so it can be tested offline.
/// </summary>
internal sealed class PreparerPass
{
    public const int ContractVersion = 1;
    public const string HeldKeyPrefix = CrashText.PreparerKeyPrefix;

    public List<PreparerDecl> Declared = new();
    public List<PluginEntry> Plugins = new();       // the pass's new entries only
    public List<LibraryDll> Libraries = new();
    public string ManagedPath, BepInExCore, GameVersion, NativeSha256, CacheRoot;
    public bool Reload;
    public Dictionary<string, string> Trusted = new(StringComparer.OrdinalIgnoreCase);     // preparer id -> SHA-256 of its file
    public HashSet<string> Disabled = new(StringComparer.OrdinalIgnoreCase);
    public CrashGuard Crash;
    public bool HoldCrashers = true;
    public Func<string, Assembly> Load = Assembly.LoadFrom;
    public Func<string, string> IndexedPath = _ => null;     // Runner's library index: assembly name -> path
    public Action<string, string> SetIndex = (_, _) => { };  // null path: out of the index
    public Func<string, string> LoadedFrom = LocationLoaded;
    public List<SkippedDll> Skipped = new();
    public TimeSpan CallLimit = TimeSpan.FromSeconds(30);
    /// <summary>True while the game is held for a blocking start (no frames to give): a Prepare call is then waited for, not polled.</summary>
    public Func<bool> Blocking = () => false;
    public Action<string> Log = _ => { };

    public readonly List<string> Notes = new();
    /// <summary>A FailClosed preparer did not run: no plugin of the pass starts.</summary>
    public bool Stopped;

    private enum Decision { Unchanged, Use, KeepOut, Skip }

    private sealed class Dll
    {
        public string Path, Sha256, AssemblyName;
        public ModFolder Folder;
        public bool IsLibrary;
        public List<PluginEntry> Entries;
        public int Order;
    }

    private sealed class Preparer
    {
        public PreparerDecl Decl;
        public bool Trusted;
        public string NotRunning;
        public object Instance;
        public MethodInfo Begin, Prepare;
        public string Root;
        public readonly Stopwatch Watch = new();
        public int Prepared, HeldClaimed, HeldUnclaimed, Rejected;
        public readonly List<string> Violations = new();
        public string Label => Decl.Label;
    }

    private sealed class Outcome
    {
        public Dll Dll;
        public Preparer By;
        public PreparerClaim Claim;
        public Decision Decision;
        public string Path, Audit, Reason;
        public List<string> LoadFirst = new(), Warn = new();
        public readonly Dictionary<string, Dll> FirstSources = new(StringComparer.OrdinalIgnoreCase);    // cache load-first file -> its published DLL (Validate)
        public string FallbackWhy;      // set: the claim's fallback applies, for this reason
        public PreparerFallback Fallback;
    }

    private readonly List<Preparer> preparers = new();
    private readonly Dictionary<string, List<(Preparer by, PreparerClaim claim)>> claims = new();
    private List<Dll> dlls;
    private DefaultAssemblyResolver resolver;
    private HashSet<string> baseReferences;

    /// <summary>Steps of the pass: the caller gives the game a frame for each (a preparer's Prepare runs on a worker meanwhile).</summary>
    public IEnumerable<object> Run()
    {
        if (Declared.Count == 0)
            yield break;
        resolver = new DefaultAssemblyResolver();
        try
        {
            dlls = Offered();
            foreach (string d in new[] { ManagedPath, BepInExCore, CacheRoot }.Concat(dlls.Select(x => x.Folder?.Path)).Distinct().Where(Directory.Exists))
                resolver.AddSearchDirectory(d);
            foreach (PreparerDecl decl in Declared)
                preparers.Add(StartOne(decl));
            foreach (Preparer p in preparers.Where(p => p.NotRunning == null))
                BeginPass(p);
            if (preparers.FirstOrDefault(p => p.Decl.FailClosed && p.NotRunning != null) is { } closed)
            {
                StopPass(closed);
                yield break;
            }
            foreach (Preparer p in preparers.Where(p => p.Trusted))
                foreach (PreparerClaim c in p.Decl.Claims)
                {
                    if (!claims.TryGetValue(c.SourceSha256, out var list))
                        claims[c.SourceSha256] = list = new();
                    if (!list.Any(x => x.by == p))
                        list.Add((p, c));
                }

            var outcomes = new List<Outcome>();
            foreach (Dll d in dlls)
            {
                var claimedBy = claims.TryGetValue(d.Sha256, out var l) ? l : new();
                if (claimedBy.Count > 1)
                {
                    outcomes.Add(new Outcome
                    {
                        Dll = d, By = claimedBy[0].by, Claim = claimedBy[0].claim,
                        Fallback = claimedBy.Any(x => x.claim.Fallback == PreparerFallback.Hold) ? PreparerFallback.Hold : PreparerFallback.Original,
                        FallbackWhy = $"{string.Join(" and ", claimedBy.Select(x => x.by.Label))} claim it, and Keel does not chain prepared images",
                    });
                    continue;
                }
                if (claimedBy.Count == 1)
                {
                    (Preparer p, PreparerClaim c) = claimedBy[0];
                    var o = new Outcome { Dll = d, By = p, Claim = c, Fallback = c.Fallback };
                    if (!c.FitsNative(NativeSha256))
                        o.FallbackWhy = $"its image is for another game build (Seapower-Scripts.dll {FileHash.Short(c.NativeSha256)}, this game has {FileHash.Short(NativeSha256 ?? "")})";
                    else if (p.NotRunning != null)
                        o.FallbackWhy = $"{p.Label} did not run ({p.NotRunning})";
                    else
                    {
                        foreach (object step in Ask(p, d, o))
                            yield return step;
                        if (p.NotRunning != null && p.Decl.FailClosed)
                        {
                            StopPass(p);
                            yield break;
                        }
                    }
                    outcomes.Add(o);
                    continue;
                }
                foreach (Preparer p in preparers.Where(p => p.NotRunning == null))
                {
                    var o = new Outcome { Dll = d, By = p };
                    foreach (object step in Ask(p, d, o))
                        yield return step;
                    if (p.NotRunning != null && p.Decl.FailClosed)
                    {
                        StopPass(p);
                        yield break;
                    }
                    if (o.Decision is Decision.KeepOut or Decision.Skip)
                    {
                        outcomes.Add(o);
                        break;
                    }
                    if (o.Decision == Decision.Use || o.LoadFirst.Count > 0)
                    {
                        string violation = $"{p.Label} asked to replace {System.IO.Path.GetFileName(d.Path)} ({d.Folder?.Label}), which it did not claim: Keel loads it as published.";
                        p.Violations.Add(violation);
                        d.Entries?.ForEach(e => e.Warnings.Add(violation));
                    }
                    d.Entries?.ForEach(e => e.Warnings.AddRange(o.Warn));
                }
            }
            foreach (Outcome o in outcomes)
                Validate(o);
            foreach (Outcome o in outcomes)
                Apply(o);
            Summaries();
        }
        finally
        {
            resolver.Dispose();
        }
    }

    // The pass's DLLs in mod-list order, then file name: plugin DLLs with an entry still to start, and the libraries; not the preparers.
    private List<Dll> Offered()
    {
        var own = new HashSet<string>(Declared.Select(d => Full(d.Dll)), StringComparer.OrdinalIgnoreCase);
        IEnumerable<Dll> plugins = Plugins.GroupBy(p => p.Dll, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Any(p => p.State == PluginState.Pending))
            .Select(g => new Dll { Path = g.Key, Sha256 = g.First().Sha256, AssemblyName = g.First().AssemblyName, Folder = g.First().Folder, Entries = g.ToList(), Order = g.Min(p => p.Order) });
        IEnumerable<Dll> libraries = Libraries.Select(l => new Dll { Path = l.Path, Sha256 = FileHash.Sha256(l.Path), AssemblyName = l.AssemblyName, Folder = l.Folder, IsLibrary = true, Order = l.Order });
        return libraries.Concat(plugins).Where(d => !own.Contains(Full(d.Path))).OrderBy(d => d.Order).ThenBy(d => d.IsLibrary ? 0 : 1).ToList();
    }

    // Trust, switch, crash hold and loading, in that order; nothing of the preparer runs before its file is known to be the trusted one.
    private Preparer StartOne(PreparerDecl decl)
    {
        var p = new Preparer { Decl = decl, Root = System.IO.Path.Combine(CacheRoot ?? "", decl.Id) };
        p.Watch.Start();
        try
        {
            bool listed = Trusted.TryGetValue(decl.Id, out string sha);
            p.Trusted = listed && string.Equals(sha, decl.Sha256, StringComparison.OrdinalIgnoreCase) && !Disabled.Contains(decl.Id);
            Preparer twin = preparers.FirstOrDefault(o => o.Decl.Id == decl.Id);
            if (twin != null)
            {
                p.Trusted = false;
                p.NotRunning = $"{twin.Label} has a preparer with the same id";
            }
            else if (Disabled.Contains(decl.Id))
                p.NotRunning = "it is in DisabledPreparers";
            else if (!p.Trusted)
                p.NotRunning = listed ? "its file changed since it was trusted" : "it is not trusted yet";
            else if (FileHash.Sha256(decl.Dll) != decl.Sha256)
                p.NotRunning = "its file changed since Keel scanned it";
            else if (Crash?.HeldPreparer(decl.Id, decl.Sha256, HoldCrashers) is { } held)
                p.NotRunning = "held after a crash: " + held;
            else if (LoadedFrom(decl.AssemblyName) is { } elsewhere && !SamePath(elsewhere, decl.Dll))
                p.NotRunning = $"an assembly named {decl.AssemblyName} is already loaded from {elsewhere}";
            else
            {
                Type type = Load(decl.Dll).GetType(decl.TypeName, throwOnError: true);
                p.Begin = type.GetMethod("BeginPass", new[] { typeof(IReadOnlyDictionary<string, object>) });
                p.Prepare = type.GetMethod("Prepare", new[] { typeof(IReadOnlyDictionary<string, object>) });
                if (p.Begin == null || p.Prepare == null || !typeof(IReadOnlyDictionary<string, object>).IsAssignableFrom(p.Prepare.ReturnType))
                    p.NotRunning = $"{decl.TypeName} lacks BeginPass or Prepare with the documented signature";
                else
                {
                    p.Instance = Activator.CreateInstance(type);
                    Directory.CreateDirectory(p.Root);
                }
            }
        }
        catch (Exception ex)
        {
            Exception inner = Reflected.Unwrap(ex);
            p.NotRunning = $"it could not be loaded: {inner.GetType().Name}: {inner.Message}";
        }
        p.Watch.Stop();
        return p;
    }

    // On the main thread: the preparer loads what it needs (its own libraries, Cecil) here.
    private void BeginPass(Preparer p)
    {
        p.Watch.Start();
        Crash?.Mark("prepare", Mark(p, frames: false));
        try
        {
            var pass = new Dictionary<string, object>
            {
                ["ContractVersion"] = ContractVersion,
                ["GameManagedPath"] = ManagedPath,
                ["GameVersion"] = GameVersion,
                ["NativeModuleSha256"] = NativeSha256,
                ["CacheRoot"] = p.Root,
                ["Dlls"] = dlls.Select(d => (IReadOnlyDictionary<string, object>)Facts(p, d)).ToList(),
                ["LoadedAssemblyNames"] = LoadedNames(),
                ["Reload"] = Reload,
            };
            p.Begin.Invoke(p.Instance, new object[] { pass });
        }
        catch (Exception ex)
        {
            Exception inner = Reflected.Unwrap(ex);
            p.NotRunning = $"BeginPass threw {inner.GetType().Name}: {inner.Message}";
        }
        finally
        {
            Crash?.Mark("done", "");
            p.Watch.Stop();
        }
    }

    // The crash journal's "prepare" detail: with frames, the game (and its running mods) went on while the preparer worked.
    private static string Mark(Preparer p, bool frames) =>
        CrashText.PreparerMark(p.Decl.Id, p.Decl.Sha256, CrashGuard.RootOf(p.Decl.TypeName), frames, p.Decl.FailClosed);

    private Dictionary<string, object> Facts(Preparer p, Dll d) => new()
    {
        ["OriginalPath"] = d.Path,
        ["Sha256OfOriginal"] = d.Sha256,
        ["FolderPath"] = d.Folder?.Path,
        ["FolderLabel"] = d.Folder?.Label,
        ["AssemblyName"] = d.AssemblyName,
        ["Claimed"] = p.Decl.Claims.Any(c => c.SourceSha256 == d.Sha256),
        ["IsLibrary"] = d.IsLibrary,
        ["Plugins"] = (d.Entries ?? new List<PluginEntry>()).Select(e => (IReadOnlyDictionary<string, object>)new Dictionary<string, object>
        {
            ["Guid"] = e.Guid, ["Name"] = e.Name, ["Version"] = e.Version?.ToString(), ["Kind"] = e.Kind.ToString(), ["TypeName"] = e.TypeName,
        }).ToList(),
    };

    // One Prepare call on a worker, the game drawing frames meanwhile (during a blocking start the game waits, so Keel waits on the
    // call). A preparer that takes longer than CallLimit gets no more calls.
    private IEnumerable<object> Ask(Preparer p, Dll d, Outcome o)
    {
        Dictionary<string, object> facts = Facts(p, d);
        Crash?.Mark("prepare", Mark(p, frames: !Blocking()));
        p.Watch.Start();
        var limit = Stopwatch.StartNew();
        Task<object> task = Task.Run(() => p.Prepare.Invoke(p.Instance, new object[] { facts }));
        while (!task.IsCompleted && limit.Elapsed < CallLimit)
        {
            if (Blocking())
                Wait(task, CallLimit - limit.Elapsed);
            else
                yield return null;
        }
        p.Watch.Stop();
        // A worker that did not answer cannot be stopped and may still run: its "prepare" mark stays open, so a crash it causes is
        // still read as inside the call, and none of this preparer's answers of the pass are used (Validate).
        if (task.IsCompleted)
            Crash?.Mark("done", "");
        string failed = null;
        if (!task.IsCompleted)
        {
            p.NotRunning = $"Prepare did not answer within {CallLimit.TotalSeconds:0} s for {System.IO.Path.GetFileName(d.Path)}";
            failed = p.NotRunning;
        }
        else if (task.IsFaulted)
        {
            Exception inner = Reflected.Unwrap(task.Exception?.InnerException ?? task.Exception);
            failed = $"{p.Label} failed on it: {inner.GetType().Name}: {inner.Message}";
        }
        else if (task.Result != null && task.Result is not IReadOnlyDictionary<string, object>)
            failed = $"{p.Label} gave an answer that is not a dictionary";
        else
        {
            var answer = (IReadOnlyDictionary<string, object>)task.Result;
            string decision = Text(answer, "Decision") ?? nameof(Decision.Unchanged);
            if (Enum.GetNames(typeof(Decision)).FirstOrDefault(n => n.Equals(decision, StringComparison.OrdinalIgnoreCase)) is not { } name)
                failed = $"{p.Label} answered '{decision}', which is not Unchanged, Use, KeepOut or Skip";
            else
            {
                o.Decision = (Decision)Enum.Parse(typeof(Decision), name);
                o.Path = Text(answer, "Path");
                o.Audit = Text(answer, "Audit");
                o.Reason = Text(answer, "Reason");
                o.LoadFirst = Texts(answer, "LoadFirst");
                o.Warn = Texts(answer, "Warn").Select(w => $"{p.Label}: {w}").ToList();
            }
        }
        if (failed == null)
            yield break;
        if (o.Claim != null)
            o.FallbackWhy = failed;
        else if (p.Decl.FailClosed)
        {
            o.Decision = Decision.KeepOut;
            o.Reason = $"it could not check this DLL ({failed})";
        }
        else
            d.Entries?.ForEach(e => e.Warnings.Add($"{p.Label} could not check it, so it loads as published: {failed}"));
    }

    private static void Wait(Task task, TimeSpan left)
    {
        try
        {
            task.Wait((int)Math.Max(1, Math.Min(left.TotalMilliseconds, int.MaxValue)));
        }
        catch (AggregateException)
        {
            // faulted: read by the caller
        }
    }

    // Every image Keel would load in place of a published file, before any of them is used: a failure applies the claim's fallback.
    private void Validate(Outcome o)
    {
        if (o.FallbackWhy != null || o.Claim == null)
            return;
        // A preparer that stopped answering later in the pass may still be writing into its cache folder: none of its images is used.
        if (o.By.NotRunning != null)
        {
            o.FallbackWhy = $"{o.By.Label} did not finish the pass ({o.By.NotRunning})";
            return;
        }
        if (o.Decision == Decision.Use && Image(o.By, o.Dll, o.Claim, o.Path) is { } why)
        {
            o.FallbackWhy = "Prepared image rejected: " + why;
            o.By.Rejected++;
            return;
        }
        if (o.LoadFirst.Count > 0 && o.Dll.IsLibrary)
        {
            o.Warn.Add($"{o.By.Label}: load-first files are for plugin DLLs; a library is found by name");
            o.LoadFirst.Clear();
        }
        foreach (string first in o.LoadFirst)
        {
            if (LoadFirstProblem(o, first) is not { } problem)
                continue;
            o.FallbackWhy = $"Prepared image rejected: load-first file {System.IO.Path.GetFileName(first)}: {problem}";
            o.By.Rejected++;
            return;
        }
    }

    // Null when the image may replace the DLL, else why not.
    private string Image(Preparer p, Dll source, PreparerClaim claim, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "Use without a Path";
        string full = Full(path);
        if (!Under(full, p.Root))
            return $"{full} is not in Keel's cache folder for {p.Label} ({p.Root})";
        if (!File.Exists(full))
            return $"{full} does not exist";
        if (FileHash.Sha256(source.Path) != source.Sha256)
            return "the published file changed while it was being prepared";
        if (!claim.FitsNative(NativeSha256))
            return "its claim is for another game build";
        try
        {
            ImageFacts was = ImageFacts.Of(source.Path), now = ImageFacts.Of(full);
            if (was.Name != now.Name || was.Version != now.Version)
                return $"it is {now.Name} {now.Version}, the published file is {was.Name} {was.Version}";
            if (now.Declares)
                return "it declares a preparer or claims of its own";
            var warnings = new List<string>();
            List<string> before = Shapes(Scanner.ScanDll(source.Path, source.Folder, warnings.Add, resolver));
            List<string> after = Shapes(Scanner.ScanDll(full, source.Folder, warnings.Add, resolver));
            if (!before.SequenceEqual(after))
                return "its plugins differ from the published file's (" + (after.Except(before).FirstOrDefault() ?? before.Except(after).First()).Split('|')[0] + ")";
            string added = now.References.FirstOrDefault(r => !was.References.Contains(r) && !Allowed(p).Contains(r));
            if (added != null)
                return $"it references {added}, which neither the published file, the game, BepInEx nor {p.Label}'s folder has";
        }
        catch (Exception ex)
        {
            return $"Keel cannot read it: {ex.Message}";
        }
        return null;
    }

    // A load-first file: a validated image of a DLL this preparer claimed, or a file of its own folder that it does not adapt. The
    // published DLL a cache image was made from is kept for Apply.
    private string LoadFirstProblem(Outcome o, string path)
    {
        Preparer p = o.By;
        string full = Full(path);
        if (!File.Exists(full))
            return "it does not exist";
        if (Under(full, p.Root))
        {
            string name;
            try
            {
                name = ImageFacts.Of(full).Name;
            }
            catch (Exception ex)
            {
                return $"Keel cannot read it: {ex.Message}";
            }
            var sources = dlls.Where(d => d.AssemblyName == name && claims.TryGetValue(d.Sha256, out var c) && c.Count == 1 && c[0].by == p).ToList();
            // Several copies (the same companion in two mod folders): the one beside the DLL that asks, else the first offered
            // when all copies are the same file.
            if (sources.Count > 1 && sources.Where(d => SameFolder(d, o.Dll)).ToList() is { Count: 1 } beside)
                sources = beside;
            if (sources.Count > 1 && sources.All(d => d.Sha256 == sources[0].Sha256))
                sources = sources.Take(1).ToList();
            if (sources.Count != 1)
                return sources.Count == 0 ? $"{p.Label} claimed no DLL of this pass named {name}" : $"{sources.Count} different claimed DLLs are named {name}";
            o.FirstSources[full] = sources[0];
            return Image(p, sources[0], claims[sources[0].Sha256][0].claim, full);
        }
        if (p.Decl.Folder != null && Under(full, Full(p.Decl.Folder.Path)))
            return p.Decl.Claims.Any(c => c.SourceSha256 == FileHash.Sha256(full)) ? $"{p.Label} claims it, so only its prepared image may load" : null;
        return $"it is neither in Keel's cache folder for {p.Label} nor in {p.Label}'s own folder";
    }

    private void Apply(Outcome o)
    {
        Dll d = o.Dll;
        Preparer p = o.By;
        string file = System.IO.Path.GetFileName(d.Path), name = System.IO.Path.GetFileNameWithoutExtension(d.Path);
        if (o.FallbackWhy == null && o.Decision == Decision.Use && LoadedFrom(d.AssemblyName) is { } elsewhere && !SamePath(elsewhere, o.Path))
            o.FallbackWhy = $"an assembly named {d.AssemblyName} is already loaded from {elsewhere}, so the game would keep using that copy";
        if (o.FallbackWhy == null && o.LoadFirst.Select(f => (f, at: LoadedFrom(ImageName(f)))).FirstOrDefault(x => x.at != null && !SamePath(x.at, x.f)) is { f: not null } loaded)
            o.FallbackWhy = $"load-first file {System.IO.Path.GetFileName(loaded.f)}: that assembly is already loaded from {loaded.at}";

        if (o.FallbackWhy != null)
        {
            if (o.Fallback == PreparerFallback.Hold)
            {
                string reason = o.FallbackWhy.StartsWith("Prepared image rejected", StringComparison.Ordinal) ? o.FallbackWhy : $"Held by {p.Label}: {o.FallbackWhy}.";
                Hold(d, reason, PluginState.NotStarted);
                p.HeldClaimed++;
            }
            else
            {
                string warning = $"{o.FallbackWhy}: loaded as published.";
                d.Entries?.ForEach(e => e.Warnings.Add(warning));
                Log($"{file} ({d.Folder?.Label}): {warning}");
            }
            return;
        }
        d.Entries?.ForEach(e => e.Warnings.AddRange(o.Warn));
        switch (o.Decision)
        {
            case Decision.KeepOut:
            case Decision.Skip:
                bool keep = o.Decision == Decision.KeepOut;
                Hold(d, $"{(keep ? "Held" : "Skipped")} by {p.Label}: {o.Reason ?? "no reason given"}", keep ? PluginState.NotStarted : PluginState.Skipped);
                if (keep && o.Claim != null)
                    p.HeldClaimed++;
                else if (keep)
                    p.HeldUnclaimed++;
                return;
            case Decision.Use:
                string image = Full(o.Path), sha = FileHash.Sha256(image), audit = o.Audit != null ? ": " + o.Audit : "";
                string indexed = IndexedPath(name);
                if (indexed == null || SamePath(indexed, d.Path))
                    SetIndex(name, image);
                AddSource(image, d.Path);
                foreach (PluginEntry e in d.Entries ?? new List<PluginEntry>())
                {
                    e.PreparedDll = image;
                    e.PreparedBy = p.Label;
                    e.PreparedSha256 = sha;
                    e.PreparedAudit = o.Audit;
                    Crash?.Mark("prepared", $"{e.Guid}\t{sha}\t{p.Label}");
                }
                p.Prepared++;
                Log($"{file} ({d.Folder?.Label}) prepared by {p.Label}{audit}; image SHA-256 {sha}, from {image}");
                break;
        }
        foreach (string first in o.LoadFirst.Select(Full))
        {
            // The hash of the file as validated now, for the report: the report is written later.
            string firstSha = FileHash.Sha256(first);
            foreach (PluginEntry e in d.Entries ?? new List<PluginEntry>())
            {
                if (!e.LoadFirst.Contains(first, StringComparer.OrdinalIgnoreCase))
                    e.LoadFirst.Add(first);
                e.LoadFirstSha256[first] = firstSha;
            }
            if (o.FirstSources.TryGetValue(first, out Dll source))
            {
                AddSource(first, source.Path);
                // As for Use: a mod that asks for the companion by name gets the image, never a published copy of it (the
                // companion's own entry may be kept out, and the index may point at another copy of the same file).
                string companion = System.IO.Path.GetFileNameWithoutExtension(source.Path), at = IndexedPath(companion);
                if (at == null || dlls.Any(x => x.Sha256 == source.Sha256 && SamePath(at, x.Path)))
                    SetIndex(companion, first);
            }
        }
    }

    // A DLL kept out: its plugins do not start, and it leaves the library index, plugin DLL or library alike, so a mod that asks for it
    // by name never gets the held file (an index entry that already points at a validated image stays). A library also gets a row.
    private void Hold(Dll d, string reason, PluginState state)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(d.Path);
        if (SamePath(IndexedPath(name), d.Path))
            SetIndex(name, null);
        if (!d.IsLibrary)
        {
            foreach (PluginEntry e in d.Entries.Where(e => e.State == PluginState.Pending))
                e.Stop(state, reason);
            return;
        }
        Skipped.Add(new SkippedDll { Path = d.Path, Folder = d.Folder, Reason = reason });
    }

    private static bool SameFolder(Dll a, Dll b) => a.Folder != null && b.Folder != null && SamePath(a.Folder.Path, b.Folder.Path);

    private void StopPass(Preparer p)
    {
        Stopped = true;
        string reason = $"Not started: {p.Label} checks every mod before it starts, and it did not run ({p.NotRunning}). To play without it, switch {p.Label} off in the Mods menu.";
        foreach (PluginEntry e in Plugins.Where(e => e.State == PluginState.Pending))
            e.Stop(PluginState.NotStarted, reason);
        Summaries();
    }

    private void Summaries()
    {
        foreach (Preparer p in preparers)
        {
            string who = $"Preparer {p.Label} ({p.Decl.Id}, SHA-256 {p.Decl.Sha256})";
            if (p.NotRunning != null)
            {
                string note = $"{who} did not run: {p.NotRunning}.";
                if (!p.Trusted && !Disabled.Contains(p.Decl.Id))
                    note += $@" To let Keel run this file, add {p.Decl.Id}={p.Decl.Sha256} to [Loading] TrustedPreparers in BepInEx\config\{Keel.Guid}.cfg.";
                if (p.Decl.FailClosed && Stopped)
                    note += $" It is FailClosed, so Keel started no plugin from the mod folders in this pass. To play without it, switch {p.Label} off in the Mods menu.";
                else if (p.Trusted)
                    note += " The DLLs it claims got their fallback.";
                Notes.Add(note);
                continue;
            }
            int notHere = p.Decl.Claims.Count(c => !dlls.Any(d => d.Sha256 == c.SourceSha256));
            Notes.Add($"{who}: trusted, {p.Watch.ElapsedMilliseconds} ms; {p.Decl.Claims.Count} claimed, {p.Prepared} prepared, {p.HeldClaimed} held (claimed), " +
                      $"{p.HeldUnclaimed} held (unclaimed), {p.Rejected} rejected, {notHere} not present.");
            Notes.AddRange(p.Violations);
        }
    }

    // What a validation compares of a plugin: what the scanner reads and the planner goes by.
    private static List<string> Shapes(IEnumerable<PluginEntry> plugins) => plugins.Select(e => string.Join("|",
            e.Guid, e.Kind, e.TypeName, e.Version, string.Join(",", e.Dependencies.Select(x => $"{x.Guid}{x.Range}{(x.Hard ? "" : "?")}")),
            string.Join(",", e.LoadBefore), string.Join(",", e.Incompatible), string.Join(",", e.Processes), e.StartEarly, e.BlockingStart, e.Exported, e.UsesAcConfig))
        .OrderBy(s => s, StringComparer.Ordinal).ToList();

    // References any image may have besides its original's: the game's, BepInEx's and its preparer folder's assemblies.
    private HashSet<string> Allowed(Preparer p)
    {
        baseReferences ??= new HashSet<string>(new[] { ManagedPath, BepInExCore }.Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d, "*.dll")).Select(System.IO.Path.GetFileNameWithoutExtension), StringComparer.OrdinalIgnoreCase);
        var allowed = new HashSet<string>(baseReferences, StringComparer.OrdinalIgnoreCase);
        if (p.Decl.Folder != null && Directory.Exists(p.Decl.Folder.Path))
            allowed.UnionWith(Directory.GetFiles(p.Decl.Folder.Path, "*.dll", SearchOption.AllDirectories).Select(System.IO.Path.GetFileNameWithoutExtension));
        return allowed;
    }

    private sealed class ImageFacts
    {
        public string Name;
        public Version Version;
        public HashSet<string> References;
        public bool Declares;

        public static ImageFacts Of(string path)
        {
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            using ModuleDefinition module = ModuleDefinition.ReadModule(stream, new ReaderParameters { ReadSymbols = false });
            return new ImageFacts
            {
                Name = module.Assembly.Name.Name,
                Version = module.Assembly.Name.Version,
                References = new HashSet<string>(module.AssemblyReferences.Select(r => r.Name), StringComparer.OrdinalIgnoreCase),
                Declares = PreparerDecl.Metadata(module.Assembly).Any(m => m.key is PreparerDecl.TypeKey or PreparerDecl.ClaimKey),
            };
        }
    }

    private static string ImageName(string path)
    {
        try
        {
            return ImageFacts.Of(Full(path)).Name;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string Text(IReadOnlyDictionary<string, object> d, string key) => d != null && d.TryGetValue(key, out object v) ? v as string : null;

    private static List<string> Texts(IReadOnlyDictionary<string, object> d, string key) =>
        d != null && d.TryGetValue(key, out object v) && v is IEnumerable<string> items ? items.Where(s => !string.IsNullOrWhiteSpace(s)).ToList() : new List<string>();

    private static string Full(string path) => System.IO.Path.GetFullPath(path);

    private static bool Under(string full, string root) =>
        !string.IsNullOrEmpty(root) && full.StartsWith(Full(root).TrimEnd('\\', '/') + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static bool SamePath(string a, string b) => !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && string.Equals(Full(a), Full(b), StringComparison.OrdinalIgnoreCase);

    private static string[] LoadedNames() => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name).Distinct().ToArray();

    // Where the assembly with that simple name was loaded from, "" for one made in memory, or null when none is loaded.
    private static string LocationLoaded(string name)
    {
        Assembly a = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(x => x.GetName().Name == name);
        if (a == null)
            return null;
        try
        {
            return a.IsDynamic ? "" : a.Location;
        }
        catch (Exception)
        {
            return "";
        }
    }

    private static readonly Dictionary<string, string> sources = new(StringComparer.OrdinalIgnoreCase);

    private static void AddSource(string image, string original)
    {
        lock (sources)
            sources[Full(image)] = original;
    }

    /// <summary>The published file a prepared image was made from (Keel.SourceOf), or null for any other path.</summary>
    internal static string SourceOf(string path)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        lock (sources)
            return sources.TryGetValue(Full(path), out string original) ? original : null;
    }
}
