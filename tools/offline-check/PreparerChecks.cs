using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System;
using Mono.Cecil;
using SeaPowerKeel.Checks;
using SeaPowerKeel.Crash;
using SeaPowerKeel.Discovery;
using SeaPowerKeel.Preparers;
using SeaPowerKeel.Reporting;
using SeaPowerKeel;

// Preparers (Preparing.cs) on stand-in DLLs made with Mono.Cecil: a plugin, a library, a preparer that only declares itself and its
// claims. The preparer's code is KeelTestPreparer below: the pass "loads" the preparer DLL as this assembly, so each check sets what it does.
internal static class PreparerChecks
{
    private const string Id = "test.preparer";

    private sealed class Fixture
    {
        public string Dir, Cache, Native;
        public ModFolder Mods, Libs, Loader;
        public List<PluginEntry> Plugins;
        public ScanFindings Found = new();
        public List<string> Warnings = new();
        public Dictionary<string, string> Index = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Loaded = new();
        public Dictionary<string, string> Pins = new(StringComparer.OrdinalIgnoreCase);
        public List<SkippedDll> Skipped = new();
        public CrashGuard Crash;
        public PluginEntry A => Plugins.Single(p => p.Guid == "a");
        public PluginEntry B => Plugins.Single(p => p.Guid == "b");
        public string Image(string file) => Path.Combine(Cache, Id, file);
    }

    public static void Run(string temp, string managed, string core, Action<bool, string> check)
    {
        Console.WriteLine("Preparers: declared and claimed in the DLL, trusted by file hash, every image checked before Keel uses it");
        string root = Path.Combine(temp, "preparers");
        string native = new string('1', 64), otherNative = new string('2', 64);
        int scenario = 0;

        Fixture Make(Func<string, string, string[]> claims, bool failClosed = true, bool aOptsOut = false)
        {
            var f = new Fixture { Dir = Path.Combine(root, (scenario++).ToString()), Native = native };
            f.Cache = Path.Combine(f.Dir, "cache");
            f.Mods = Folder(f.Dir, "Mods", 0);
            f.Libs = Folder(f.Dir, "Libs", 1);
            f.Loader = Folder(f.Dir, "Loader", 2);
            Mod(Path.Combine(f.Mods.Path, "A.dll"), "A", "a", metadata: aOptsOut ? new[] { (PreparerDecl.NoPreparingKey, "true") } : null);
            Mod(Path.Combine(f.Mods.Path, "B.dll"), "B", "b");
            Mod(Path.Combine(f.Libs.Path, "C.dll"), "C", null);
            string a = FileHash.ReadSha256(Path.Combine(f.Mods.Path, "A.dll")), c = FileHash.ReadSha256(Path.Combine(f.Libs.Path, "C.dll"));
            var meta = new List<(string, string)> { (PreparerDecl.TypeKey, typeof(KeelTestPreparer).FullName), (PreparerDecl.IdKey, Id) };
            if (failClosed)
                meta.Add((PreparerDecl.FailClosedKey, "true"));
            meta.AddRange(claims(a, c).Select(x => (PreparerDecl.ClaimKey, x)));
            Mod(Path.Combine(f.Loader.Path, "TestLoader.dll"), "TestLoader", null, metadata: meta.ToArray());
            f.Plugins = Scanner.Scan(new[] { f.Mods, f.Libs, f.Loader }, new GameBuild(null, managed), f.Warnings.Add, new List<SkippedDll>(), f.Found, managed, core);
            foreach (string dll in Directory.GetFiles(f.Dir, "*.dll", SearchOption.AllDirectories))
                f.Index.TryAdd(Path.GetFileNameWithoutExtension(dll), dll);
            return f;
        }

        PreparerPass Pass(Fixture f, string trust = null, TimeSpan? limit = null, PreparerDecl more = null, bool modsRunning = true)
        {
            var pass = new PreparerPass
            {
                Declared = f.Found.Preparers.Concat(more == null ? Array.Empty<PreparerDecl>() : new[] { more }).ToList(), CallLimit = limit ?? TimeSpan.FromSeconds(30), Plugins = f.Plugins, Libraries = f.Found.Libraries,
                ManagedPath = managed, BepInExCore = core, GameVersion = "0.9.3-test", NativeSha256 = f.Native, CacheRoot = f.Cache,
                Load = _ => typeof(KeelTestPreparer).Assembly, IndexedPath = n => f.Index.TryGetValue(n, out string p) ? p : null,
                SetIndex = (n, p) => { if (p == null) f.Index.Remove(n); else f.Index[n] = p; },
                LoadedFrom = n => f.Loaded.TryGetValue(n, out string at) ? at : null, Skipped = f.Skipped, Crash = f.Crash,
                Pin = (path, sha) => f.Pins[Path.GetFullPath(path)] = sha, ModsRunning = () => modsRunning,
            };
            foreach (PreparerDecl d in pass.Declared)
                pass.Trusted[d.Id] = trust ?? d.Sha256;
            foreach (object _ in pass.Run())
            {
            }
            return pass;
        }

        string Hold(string sha) => $"{sha}|native={native}|fallback=hold";
        string Original(string sha) => $"{sha}|native={native}|fallback=original";
        void Answer(Func<IReadOnlyDictionary<string, object>, Dictionary<string, object>> answer) =>
            KeelTestPreparer.OnPrepare = d => answer(d);
        bool Is(IReadOnlyDictionary<string, object> d, string file) => Path.GetFileName((string)d["OriginalPath"]) == file;
        void Reset()
        {
            KeelTestPreparer.OnBegin = _ => { };
            KeelTestPreparer.OnPrepare = _ => null;
            KeelTestPreparer.Asked.Clear();
        }

        // Declaration and claims, read as data at scan time.
        Reset();
        Fixture scan = Make((a, c) => new[] { Hold(a), $"{a}|native={native.Substring(0, 12)}|fallback=hold", $"{c}|native=*|fallback=later" });
        PreparerDecl decl = scan.Found.Preparers.SingleOrDefault();
        check(decl != null && decl.Id == Id && decl.FailClosed && decl.TypeName == typeof(KeelTestPreparer).FullName && decl.Sha256.Length == 64,
            "the scanner reads the preparer's type, id, FailClosed and its file's SHA-256 from assembly metadata");
        check(decl?.Claims.Count == 1 && scan.Warnings.Count(w => w.Contains("refused")) == 2 && scan.Warnings.Any(w => w.Contains("full SHA-256 of Seapower-Scripts.dll")),
            "a claim with a short native= prefix or an unknown fallback is refused when it is read");
        check(scan.Found.Libraries.Select(l => l.AssemblyName).SequenceEqual(new[] { "C" }), "the libraries are recorded; the preparer's own DLL is not offered as one");

        // Use on a claimed DLL.
        Reset();
        Fixture use = Make((a, c) => new[] { Hold(a) });
        Directory.CreateDirectory(Path.Combine(use.Dir, "journal"));
        use.Crash = new CrashGuard(Path.Combine(use.Dir, "journal"), null);
        string original = use.A.Dll, originalSha = use.A.Sha256;
        Answer(d => Is(d, "A.dll") ? MakeImage(use.Image("A.dll"), "A", "a", variant: 1) : null);
        PreparerPass run = Pass(use);
        check(use.A.PreparedDll == Path.GetFullPath(use.Image("A.dll")) && use.A.LoadPath == use.A.PreparedDll && use.A.Dll == original && use.A.Sha256 == originalSha
              && use.A.PreparedSha256 == FileHash.Sha256(use.Image("A.dll")) && use.A.State == PluginState.Pending,
            "Use on a claimed DLL: Keel loads the image, while Dll and its SHA-256 stay the published file's");
        check(use.Index["A"] == use.A.PreparedDll && PreparerPass.SourceOf(use.A.PreparedDll) == original, "the library index hands out the image, and Keel.SourceOf names the published file");
        check(run.Notes.Any(n => n.Contains("trusted") && n.Contains("1 claimed, 1 prepared")), "the preparer's summary note counts what it did");
        string report = Report.Text(use.Plugins, "test", run.Notes);
        check(report.Contains("prepared by Loader: 2 calls rewritten; image SHA-256 " + use.A.PreparedSha256) && report.Contains("SHA-256 " + originalSha),
            "the report names the preparer, its audit and both hashes");
        check(CrashText.ReadLines(Path.Combine(use.Dir, "journal", KeelNames.JournalFile)).Any(l => l == $"prepared\ta\t{use.A.PreparedSha256}\tLoader")
              && KeelTestPreparer.LastPass?["NativeModuleSha256"] as string == native && (int)KeelTestPreparer.LastPass["ContractVersion"] == PreparerPass.ContractVersion,
            "the journal records the prepared image, and BeginPass gets the pass facts");
        use.Crash.Mark("quit", "");
        Assembly loadedImage = Assembly.LoadFrom(use.A.PreparedDll);
        check(Keel.SourceOf(loadedImage) == original && Keel.SourceOf(typeof(PreparerChecks).Assembly) == null, "Keel.SourceOf on a loaded image and on any other assembly");

        check(use.Pins.TryGetValue(use.A.PreparedDll, out string pinned) && pinned == use.A.PreparedSha256,
            "the validated image is pinned with its SHA-256, so Runner loads it only while the file is unchanged");

        // A worker call at start-up (no mod runs yet) is marked like a main-thread call: a crash in it is the preparer's.
        Reset();
        Fixture early = Make((a, c) => new[] { Hold(a) });
        Directory.CreateDirectory(Path.Combine(early.Dir, "journal"));
        early.Crash = new CrashGuard(Path.Combine(early.Dir, "journal"), null);
        Answer(d => null);
        Pass(early, modsRunning: false);
        List<string> marks = CrashText.ReadLines(Path.Combine(early.Dir, "journal", KeelNames.JournalFile)).Where(l => l.StartsWith("prepare	")).ToList();
        check(marks.Count > 1 && marks.All(l => l.Split('	')[4] == "main"), "worker calls while no mod runs yet are marked 'main', so a crash in one is put on the preparer");
        early.Crash.Mark("quit", "");

        // The author opted out of prepared copies.
        Reset();
        Fixture optOut = Make((a, c) => new[] { Hold(a) }, aOptsOut: true);
        Answer(d => Is(d, "A.dll") ? MakeImage(optOut.Image("A.dll"), "A", "a", variant: 1) : null);
        Pass(optOut);
        check(optOut.A.NoPreparing && optOut.A.PreparedDll == null && optOut.A.State == PluginState.NotStarted && optOut.A.Reason.Contains("Keel.NoPreparing")
              && !KeelTestPreparer.Asked.Any(x => x == "A.dll"), "Keel.NoPreparing: the claim's fallback applies, and the preparer is not asked for a copy");
        Reset();
        Fixture optOutKeep = Make((a, c) => new[] { Hold(c) }, aOptsOut: true);
        Answer(d => Is(d, "A.dll") ? new Dictionary<string, object> { ["Decision"] = "KeepOut", ["Reason"] = "crashes on this build" } : null);
        Pass(optOutKeep);
        check(optOutKeep.A.State == PluginState.NotStarted && optOutKeep.A.Reason.Contains("crashes on this build"),
            "Keel.NoPreparing does not stop a preparer from keeping the DLL out (visible in the report)");

        // Not trusted yet: offered in the report.
        Reset();
        Fixture waiting = Make((a, c) => new[] { Original(a) }, failClosed: false);
        run = Pass(waiting, trust: new string('0', 64));
        check(run.Untrusted.Select(d => d.Id).SequenceEqual(new[] { Id }) && run.Notes.Any(n => n.Contains("Trust it below")) && waiting.A.State == PluginState.Pending
              && !KeelTestPreparer.Asked.Any(), "a preparer whose file is not trusted runs nothing and is offered for Trust in the report");

        // Use on a DLL it did not claim.
        Reset();
        Fixture unclaimed = Make((a, c) => new[] { Hold(a) });
        Answer(d => Is(d, "B.dll") ? MakeImage(unclaimed.Image("B.dll"), "B", "b", variant: 1) : null);
        run = Pass(unclaimed);
        check(unclaimed.B.PreparedDll == null && unclaimed.B.State == PluginState.Pending && unclaimed.B.Warnings.Any(w => w.Contains("did not claim"))
              && run.Notes.Any(n => n.Contains("did not claim")), "Use on an unclaimed DLL: it loads as published, and the violation is noted");

        // Images that are not the published DLL's.
        Reset();
        Fixture renamed = Make((a, c) => new[] { Hold(a) });
        Answer(d => Is(d, "A.dll") ? MakeImage(renamed.Image("A.dll"), "A", "a.renamed", variant: 1) : null);
        Pass(renamed);
        check(renamed.A.State == PluginState.NotStarted && renamed.A.Reason.StartsWith("Prepared image rejected") && renamed.A.Reason.Contains("plugins differ")
              && renamed.A.PreparedDll == null, "an image that renames the plugin id: the claim's fallback (hold) applies");
        Reset();
        Fixture referencing = Make((a, c) => new[] { Original(a) });
        Answer(d => Is(d, "A.dll") ? MakeImage(referencing.Image("A.dll"), "A", "a", variant: 1, reference: "Evil") : null);
        Pass(referencing);
        check(referencing.A.State == PluginState.Pending && referencing.A.PreparedDll == null
              && referencing.A.Warnings.Any(w => w.Contains("references Evil") && w.Contains("loaded as published")),
            "an image with a new reference: the claim's fallback (original) applies");
        Reset();
        Fixture outside = Make((a, c) => new[] { Hold(a) });
        Answer(d => Is(d, "A.dll") ? MakeImage(Path.Combine(outside.Dir, "elsewhere", "A.dll"), "A", "a", variant: 1) : null);
        Pass(outside);
        check(outside.A.State == PluginState.NotStarted && outside.A.Reason.Contains("not in Keel's cache folder"), "an image outside Keel's cache folder for the preparer is refused");
        Reset();
        Fixture already = Make((a, c) => new[] { Original(a) });
        already.Loaded["A"] = already.A.Dll;
        Answer(d => Is(d, "A.dll") ? MakeImage(already.Image("A.dll"), "A", "a", variant: 1) : null);
        Pass(already);
        check(already.A.PreparedDll == null && already.A.Warnings.Any(w => w.Contains("already loaded")), "an assembly of that name already loaded from another path: the fallback, never a second copy");

        // The game build of the claim.
        Reset();
        Fixture build = Make((a, c) => new[] { $"{a}|native={otherNative}|fallback=hold" });
        Pass(build);
        check(build.A.State == PluginState.NotStarted && build.A.Reason.StartsWith("Held by Loader") && !KeelTestPreparer.Asked.Contains("A.dll")
              && KeelTestPreparer.Asked.Contains("B.dll"), "a claim for another game build: held, and the preparer is never asked about that DLL");

        // Load-first files.
        Reset();
        Fixture first = Make((a, c) => new[] { Hold(a), Hold(c) });
        Answer(d => Is(d, "A.dll") ? new Dictionary<string, object> { ["LoadFirst"] = new[] { MakeImage(first.Image("D.dll"), "D", null)["Path"] as string } } : null);
        Pass(first);
        check(first.A.State == PluginState.NotStarted && first.A.Reason.Contains("load-first file D.dll") && first.A.LoadFirst.Count == 0,
            "a load-first cache file that is no image of a claimed DLL is refused");
        Reset();
        Fixture companion = Make((a, c) => new[] { Hold(a), Hold(c) });
        Answer(d => Is(d, "C.dll") ? MakeImage(companion.Image("C.dll"), "C", null, variant: 1)
                  : Is(d, "A.dll") ? new Dictionary<string, object> { ["LoadFirst"] = new[] { companion.Image("C.dll") } } : null);
        Pass(companion);
        check(companion.A.State == PluginState.Pending && companion.A.LoadFirst.SequenceEqual(new[] { Path.GetFullPath(companion.Image("C.dll")) })
              && companion.Index["C"] == Path.GetFullPath(companion.Image("C.dll")), "a validated companion image: loaded first, and found by name in place of the library");
        Reset();
        Fixture keptCompanion = Make((a, c) => new[] { Hold(a), Hold(c) });
        Answer(d => Is(d, "A.dll") ? new Dictionary<string, object> { ["LoadFirst"] = new[] { MakeImage(keptCompanion.Image("C.dll"), "C", null, variant: 1)["Path"] as string } }
                  : Is(d, "C.dll") ? new Dictionary<string, object> { ["Decision"] = "KeepOut", ["Reason"] = "started by A" } : null);
        Pass(keptCompanion);
        check(keptCompanion.A.State == PluginState.Pending && keptCompanion.A.LoadFirst.Count == 1
              && keptCompanion.Index["C"] == Path.GetFullPath(keptCompanion.Image("C.dll")) && PreparerPass.SourceOf(keptCompanion.Image("C.dll")) == Path.Combine(keptCompanion.Libs.Path, "C.dll"),
            "a companion kept out on its own, with its image loaded first: the library index hands out the image, never the published file");

        // Holds.
        Reset();
        Fixture keepOut = Make((a, c) => new[] { Hold(a) });
        Answer(d => Is(d, "B.dll") ? new Dictionary<string, object> { ["Decision"] = "KeepOut", ["Reason"] = "not a reviewed pin" }
                  : Is(d, "C.dll") ? new Dictionary<string, object> { ["Decision"] = "Skip", ["Reason"] = "not for this pack" } : null);
        run = Pass(keepOut);
        check(keepOut.B.State == PluginState.NotStarted && keepOut.B.Reason == "Held by Loader: not a reviewed pin" && run.Notes.Any(n => n.Contains("1 held (unclaimed)")),
            "KeepOut on an unclaimed DLL: NOT STARTED with the preparer's reason, counted in its note");
        check(!keepOut.Index.ContainsKey("C") && keepOut.Skipped.Any(s => s.Reason == "Skipped by Loader: not for this pack"), "Skip on a library: out of the index, with a row");
        Reset();
        Fixture both = Make((a, c) => new[] { Original(a) });
        PreparerDecl second = Twin(both, Id + ".two", Hold(both.A.Sha256));
        Pass(both, more: second);
        check(both.A.State == PluginState.NotStarted && both.A.Reason.Contains("Loader and Loader2 claim it") && !KeelTestPreparer.Asked.Contains("A.dll"),
            "a DLL two preparers claim is never replaced, and the stricter fallback applies");

        // A held plugin DLL leaves the by-name lookup too, unless a validated image took its place.
        Reset();
        Fixture heldPlugin = Make((a, c) => new[] { Hold(a) });
        Answer(d => Is(d, "A.dll") ? MakeImage(heldPlugin.Image("A.dll"), "A", "a.renamed", variant: 1)
                  : Is(d, "B.dll") ? new Dictionary<string, object> { ["Decision"] = "KeepOut", ["Reason"] = "not reviewed" } : null);
        Pass(heldPlugin);
        check(heldPlugin.A.State == PluginState.NotStarted && !heldPlugin.Index.ContainsKey("A") && heldPlugin.B.State == PluginState.NotStarted && !heldPlugin.Index.ContainsKey("B"),
            "KeepOut, or a rejected image with fallback=hold, on a plugin DLL: it leaves the library index, so no mod gets it by name");

        // Several copies of a claimed companion that are the same file: the first offered is the source.
        Reset();
        Fixture copies = Make((a, c) => new[] { Hold(a), Hold(c) });
        ModFolder libs2 = Folder(copies.Dir, "Libs2", 3);
        File.Copy(Path.Combine(copies.Libs.Path, "C.dll"), Path.Combine(libs2.Path, "C.dll"));
        copies.Found = new ScanFindings();
        copies.Plugins = Scanner.Scan(new[] { copies.Mods, copies.Libs, copies.Loader, libs2 }, new GameBuild(null, managed), copies.Warnings.Add, new List<SkippedDll>(), copies.Found, managed, core);
        copies.Index["C"] = Path.Combine(libs2.Path, "C.dll");
        Answer(d => Is(d, "A.dll") ? new Dictionary<string, object> { ["LoadFirst"] = new[] { MakeImage(copies.Image("C.dll"), "C", null, variant: 1)["Path"] as string } } : null);
        Pass(copies);
        check(copies.A.State == PluginState.Pending && copies.A.LoadFirst.Count == 1 && PreparerPass.SourceOf(copies.Image("C.dll")) == Path.Combine(copies.Libs.Path, "C.dll")
              && copies.Index["C"] == Path.GetFullPath(copies.Image("C.dll")),
            "two identical copies of a claimed companion: the image is accepted, its source is the first copy offered, and the lookup hands out the image");

        // A load-first file's hash is the one Keel validated; no audit leaves out ": audit".
        Reset();
        Fixture noAudit = Make((a, c) => new[] { Hold(a), Hold(c) });
        Answer(d => Is(d, "A.dll") ? new Dictionary<string, object>
        {
            ["Decision"] = "Use", ["Path"] = MakeImage(noAudit.Image("A.dll"), "A", "a", variant: 1)["Path"],
            ["LoadFirst"] = new[] { MakeImage(noAudit.Image("C.dll"), "C", null, variant: 1)["Path"] as string }
        } : null);
        run = Pass(noAudit);
        string validated = FileHash.Sha256(noAudit.Image("C.dll"));
        File.AppendAllText(noAudit.Image("C.dll"), "changed later");
        string noAuditReport = Report.Text(noAudit.Plugins, "test", run.Notes);
        check(noAudit.A.PreparedDll != null && noAuditReport.Contains("prepared by Loader; image SHA-256 ") && !noAuditReport.Contains("Loader: ;")
              && noAuditReport.Contains("loaded first: C.dll SHA-256 " + validated), "without an audit the report says 'prepared by Loader;', and a load-first line shows the hash Keel validated");

        // A preparer that times out later in the pass: none of its earlier images is used.
        Reset();
        Fixture late = Make((a, c) => new[] { Hold(a) }, failClosed: false);
        Answer(d =>
        {
            if (Is(d, "A.dll"))
                return MakeImage(late.Image("A.dll"), "A", "a", variant: 1);
            if (Is(d, "B.dll"))
                System.Threading.Thread.Sleep(1500);
            return null;
        });
        Pass(late, limit: TimeSpan.FromMilliseconds(300));
        check(late.A.PreparedDll == null && late.A.State == PluginState.NotStarted && late.A.Reason.Contains("did not finish the pass"),
            "a preparer that times out later in the pass: its earlier Use gets the claim's fallback, never the image");

        // A blocking start: the game waits, so Keel waits on the call instead of spinning through steps.
        Reset();
        Fixture blocking = Make((a, c) => new[] { Hold(a) });
        Answer(d => { System.Threading.Thread.Sleep(100); return null; });
        int steps = 0;
        var blockingPass = new PreparerPass
        {
            Declared = blocking.Found.Preparers, Plugins = blocking.Plugins, Libraries = blocking.Found.Libraries, ManagedPath = managed, BepInExCore = core,
            GameVersion = "0.9.3-test", NativeSha256 = blocking.Native, CacheRoot = blocking.Cache, Load = _ => typeof(KeelTestPreparer).Assembly,
            IndexedPath = n => blocking.Index.TryGetValue(n, out string p) ? p : null, SetIndex = (n, p) => { }, LoadedFrom = _ => null, Blocking = () => true,
        };
        blockingPass.Trusted[Id] = blocking.Found.Preparers[0].Sha256;
        foreach (object _ in blockingPass.Run())
            steps++;
        check(steps == 0 && KeelTestPreparer.Asked.Count >= 3 && blocking.A.State == PluginState.Pending, "during a blocking start each call is waited for: no steps are given back");

        // A FailClosed preparer that does not run stops the pass.
        Reset();
        Fixture begin = Make((a, c) => new[] { Hold(a) });
        KeelTestPreparer.OnBegin = _ => throw new InvalidOperationException("no Cecil");
        run = Pass(begin);
        check(run.Stopped && begin.Plugins.All(p => p.State == PluginState.NotStarted && p.Reason.Contains("BeginPass threw InvalidOperationException"))
              && run.Notes.Any(n => n.Contains("The mods stay held until it runs") && n.Contains("Switch the pack off in the Mods menu")), "BeginPass throws: with FailClosed no mod-folder plugin starts, and the note says the way back");
        Reset();
        Fixture slow = Make((a, c) => new[] { Hold(a) });
        Answer(d => { System.Threading.Thread.Sleep(1500); return null; });
        PreparerPass timed = Pass(slow, limit: TimeSpan.FromMilliseconds(200));
        check(timed.Stopped && slow.Plugins.All(p => p.State == PluginState.NotStarted && p.Reason.Contains("did not answer within")), "Prepare times out: the same pass-wide stop");
        Reset();
        Fixture untrusted = Make((a, c) => new[] { Hold(a) });
        run = Pass(untrusted, new string('0', 64));
        check(run.Stopped && untrusted.A.State == PluginState.NotStarted && KeelTestPreparer.Asked.Count == 0
              && run.Notes.Any(n => n.Contains("changed since it was trusted") && n.Contains("Trust it below")) && run.Untrusted.Count == 1,
            "a preparer whose file is not the trusted one never runs; the note points to Trust in the report");
        Reset();
        Fixture loose = Make((a, c) => new[] { Hold(a) }, failClosed: false);
        KeelTestPreparer.OnBegin = _ => throw new InvalidOperationException("broken");
        run = Pass(loose);
        check(!run.Stopped && loose.A.State == PluginState.NotStarted && loose.A.Reason.StartsWith("Held by Loader: Loader did not run") && loose.B.State == PluginState.Pending,
            "without FailClosed a failed preparer only applies its claims' fallbacks");

        // Crashes.
        string crashDir = Path.Combine(root, "crash");
        Directory.CreateDirectory(crashDir);
        Reset();
        Fixture crashed = Make((a, c) => new[] { Hold(a) });
        string loaderSha = crashed.Found.Preparers[0].Sha256;
        string mainMark = CrashText.PreparerMark(Id, loaderSha, "KeelTestPreparer", frames: false, failClosed: true);
        File.WriteAllLines(Path.Combine(crashDir, KeelNames.JournalFile), new[] { "session\tx", $"prepare\t{mainMark}" });
        CrashText.Journal j = CrashText.ReadJournal(CrashText.ReadLines(Path.Combine(crashDir, KeelNames.JournalFile)));
        check(j.Unclean && j.Step == "prepare" && j.Preparer == Id && j.Guid == null && j.PreparerSha256 == loaderSha && j.PreparerRoot == "KeelTestPreparer"
              && !j.PreparerFrames && j.PreparerFailClosed && CrashText.ReadJournal(new[] { "session\tx", $"prepare\t{mainMark}", "done\t" }).Step == null,
            "the journal's prepare mark names the preparer, its code root and whether frames ran, until done");
        var notes = new List<string>();
        crashed.Crash = new CrashGuard(crashDir, null);
        crashed.Crash.Apply(crashed.Plugins, true, notes.Add);
        run = Pass(crashed);
        check(notes.Single().Contains(Id) && run.Stopped && crashed.A.Reason.Contains("held after a crash"), "a crash inside a preparer's call: held at the next start (and FailClosed stops the pass)");
        crashed.Crash.Mark("quit", "");
        bool wasHeld = CrashText.ReadLines(Path.Combine(crashDir, KeelNames.HeldFile)).Any(l => l.StartsWith(PreparerPass.HeldKeyPrefix + Id + "\t", StringComparison.Ordinal));
        check(wasHeld && new CrashGuard(crashDir, null).HeldPreparer(Id, new string('9', 64), true) == null && !File.Exists(Path.Combine(crashDir, KeelNames.HeldFile)),
            "a new preparer file releases its hold");

        // A crash during a worker call, while the game drew frames: the preparer only when its code is on top of the stack.
        string framesMark = CrashText.PreparerMark(Id, loaderSha, "KeelTestPreparer", frames: true, failClosed: true);
        CrashText.Journal framesJournal = CrashText.ReadJournal(new[] { "session\tx", $"prepare\t{framesMark}" });
        string otherStack = "  at OtherMod.Patch.Update () [0x00000]\n  at UnityEngine.Something ()";
        string preparerStack = "  at KeelTestPreparer.Prepare (System.Collections.Generic.IReadOnlyDictionary`2) [0x00000]\n  at System.Threading.Tasks.Task.Execute ()";
        check(!CrashText.OnPreparer(framesJournal, otherStack, new[] { "OtherMod" }) && CrashText.OnPreparer(framesJournal, preparerStack, new[] { "OtherMod" })
              && !CrashText.OnPreparer(framesJournal, null, new[] { "OtherMod" }) && CrashText.OnPreparer(j, otherStack, new[] { "OtherMod" }),
            "a crash with frames running is the preparer's only with its code on top of the stack; with no frames it is the preparer's");
        string framesDir = Path.Combine(root, "crash-frames");
        Directory.CreateDirectory(framesDir);
        File.WriteAllLines(Path.Combine(framesDir, KeelNames.JournalFile), new[] { "session\tx", $"prepare\t{framesMark}" });
        File.WriteAllText(Path.Combine(framesDir, KeelNames.StackFile), otherStack);
        notes.Clear();
        var framesGuard = new CrashGuard(framesDir, null);
        framesGuard.Apply(crashed.Plugins, true, notes.Add);
        framesGuard.Mark("quit", "");
        check(!CrashText.ReadLines(Path.Combine(framesDir, KeelNames.HeldFile)).Any(l => l.StartsWith(PreparerPass.HeldKeyPrefix, StringComparison.Ordinal))
              && notes.Single().Contains("its code is not on the crash's stack"), "a crash in other code while a worker call ran: the preparer is not held");
        string onTopDir = Path.Combine(root, "crash-ontop");
        Directory.CreateDirectory(onTopDir);
        File.WriteAllLines(Path.Combine(onTopDir, KeelNames.JournalFile), new[] { "session\tx", $"prepare\t{framesMark}" });
        File.WriteAllText(Path.Combine(onTopDir, KeelNames.StackFile), preparerStack);
        notes.Clear();
        var onTop = new CrashGuard(onTopDir, null);
        onTop.Apply(crashed.Plugins, true, notes.Add);
        onTop.Mark("quit", "");
        check(CrashText.ReadLines(Path.Combine(onTopDir, KeelNames.HeldFile)).Any(l => l.StartsWith(PreparerPass.HeldKeyPrefix + Id + "\t", StringComparison.Ordinal))
              && notes.Single().Contains("The mods stay held while the pack is held"), "the preparer's code on top of the stack: it is held, and the note says FailClosed stops the mods");
        string keptDir = Path.Combine(root, "crash-kept");
        Directory.CreateDirectory(keptDir);
        File.WriteAllLines(Path.Combine(keptDir, KeelNames.JournalFile), new[] { "session\tx", $"prepare\t{mainMark}" });
        File.WriteAllText(Path.Combine(keptDir, KeelNames.KeepFile), PreparerPass.HeldKeyPrefix + Id);
        var kept = new CrashGuard(keptDir, null);
        kept.Apply(crashed.Plugins, true, _ => { });
        kept.Mark("quit", "");
        check(!File.Exists(Path.Combine(keptDir, KeelNames.HeldFile)) || !CrashText.ReadLines(Path.Combine(keptDir, KeelNames.HeldFile)).Any(),
            "the player's keep-on answer in the crash window covers the preparer too");

        Reset();
        string stampDir = Path.Combine(root, "stamp");
        Directory.CreateDirectory(stampDir);
        Fixture stamped = Make((a, c) => new[] { Hold(a) });
        File.WriteAllLines(Path.Combine(stampDir, KeelNames.JournalFile), new[] { "session\tx", $"prepared\ta\t{new string('5', 64)}\tLoader", "start\ta" });
        var held = new CrashGuard(stampDir, null);
        notes.Clear();
        held.Apply(stamped.Plugins, true, notes.Add);
        string line = CrashText.ReadLines(Path.Combine(stampDir, KeelNames.HeldFile)).Single();
        check(stamped.A.State == PluginState.Pending && line.Contains("|" + new string('5', 64)) && notes.Single().Contains("loaded as prepared by Loader"),
            "a crash in a prepared plugin: the hold stamp carries the image's SHA-256 and waits for the preparers");
        stamped.A.PreparedSha256 = new string('5', 64);
        held.HoldPrepared(stamped.Plugins, true);
        check(stamped.A.State == PluginState.NotStarted, "the same image again: the mod stays out");
        held.Mark("quit", "");
        var next = new CrashGuard(stampDir, null);
        stamped.A.Stop(PluginState.Pending, "");
        next.Apply(stamped.Plugins, true, _ => { });
        stamped.A.PreparedSha256 = new string('6', 64);
        next.HoldPrepared(stamped.Plugins, true);
        next.Mark("quit", "");
        check(stamped.A.State == PluginState.Pending && !File.Exists(Path.Combine(stampDir, KeelNames.HeldFile)), "a new image (a new preparer release) releases the hold");
        Reset();
    }

    // A second preparer with its own id and claim, made like the first.
    /// <summary>The message boxes say facts: what a preparer is, what each button does, the numbers.</summary>
    public static void Texts(Action<bool, string> check)
    {
        Console.WriteLine("Preparer message boxes: facts, what a preparer is, what each button does");
        string sha = new string('a', 64), old = new string('b', 64);
        string ask = PreparerText.Question(new[] { new PreparerText.Ask { Label = "MNO", Sha256 = sha, Claimed = 37, Held = 214, FailClosed = true } });
        check(ask.StartsWith("Preparer not trusted\n" + PreparerText.What) && ask.Contains("Changes:  up to 37 mod DLL(s)")
              && ask.Contains("Held until you decide:  214 mod(s)") && ask.Contains("Trust: allows this pack's changes to other mods' code")
              && ask.Contains("Play without: mods start unchanged, this start only.") && !ask.Contains("Keel"),
            "not trusted: the title, what a preparer is, the numbers and each button; the top bar names Keel, the text does not");
        string changed = PreparerText.Question(new[] { new PreparerText.Ask { Label = "MNO", Sha256 = sha, TrustedSha256 = old, Claimed = 2 } });
        check(changed.StartsWith("Preparer changed since you trusted it") && changed.Contains("Trusted:  SHA-256 " + old)
              && changed.Contains("Now:  SHA-256 " + sha) && !changed.Contains("Held until"),
            "changed since trusted: both hashes; no held line when the pack is not FailClosed");
        var held = Enumerable.Range(1, 10).Select(i => ($"Mod {i}", "copy rejected")).ToList();
        string after = PreparerText.After("MNO", 37, held, null);
        check(after.StartsWith("Caution: modified mods running") && after.Contains("Modified:  37 mod DLL(s)") && after.Contains("not by the mods' authors")
              && after.Contains("Held:  10 mod(s)") && after.Contains("and 2 more") && after.Contains("Bugs:  report to the pack first"),
            "after the pass: the caution, the modified count, the held list cut after 8");
        string stopped = PreparerText.After("MNO", 0, new List<(string, string)>(), "it is not trusted yet", 214);
        check(stopped.StartsWith("Mods held: a preparer did not run") && stopped.Contains("Reason:  it is not trusted yet") && stopped.Contains("Held:  214 mod(s)")
              && stopped.Contains("Trust it in the report"), "a stopped pass: the reason and how to start the mods");
        string trustHeld = PreparerPass.HeldReason("MNO", "it is not trusted yet"), crashHeld = PreparerPass.HeldReason("MNO", "held after a crash: The last game ended ...");
        check(trustHeld == "Held until MNO runs: not trusted yet. Trust it at the top of this report, or switch the pack off in the Mods menu."
              && crashHeld == "Held until MNO runs: held after a crash. Switch the pack off in the Mods menu to start this mod without it.",
            "a held mod's reason: which pack, why it did not run, how to start the mod (facts only)");
    }

    private static PreparerDecl Twin(Fixture f, string id, string claim)
    {
        ModFolder folder = Folder(f.Dir, "Loader2", 3);
        string dll = Path.Combine(folder.Path, "TestLoader2.dll");
        Mod(dll, "TestLoader2", null, metadata: new[] { (PreparerDecl.TypeKey, typeof(KeelTestPreparer).FullName), (PreparerDecl.IdKey, id), (PreparerDecl.ClaimKey, claim) });
        var found = new ScanFindings();
        Scanner.Scan(new[] { folder }, new GameBuild(null, null), _ => { }, null, found);
        return found.Preparers.Single();
    }

    private static ModFolder Folder(string dir, string name, int order)
    {
        string path = Path.Combine(dir, name);
        Directory.CreateDirectory(path);
        return new ModFolder { Path = path, Name = name, Enabled = true, Order = order };
    }

    private static Dictionary<string, object> MakeImage(string path, string name, string guid, int variant = 0, string reference = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        Mod(path, name, guid, variant, reference);
        return new Dictionary<string, object> { ["Decision"] = "Use", ["Path"] = path, ["Audit"] = "2 calls rewritten" };
    }

    // A DLL with a BepInEx plugin class (guid given) or none (a library); variant changes its bytes only.
    private static void Mod(string path, string name, string guid, int variant = 0, string reference = null, (string key, string value)[] metadata = null)
    {
        using AssemblyDefinition asm = AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, new Version(1, 0, 0, 0)), name, ModuleKind.Dll);
        ModuleDefinition m = asm.MainModule;
        var bepInEx = new AssemblyNameReference("BepInEx", new Version(5, 4, 0, 0));
        m.AssemblyReferences.Add(bepInEx);
        if (guid != null)
        {
            var plugin = new TypeDefinition(name, "Plugin", Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class, new TypeReference("BepInEx", "BaseUnityPlugin", m, bepInEx));
            var ctor = new MethodReference(".ctor", m.TypeSystem.Void, new TypeReference("BepInEx", "BepInPlugin", m, bepInEx)) { HasThis = true };
            for (int i = 0; i < 3; i++)
                ctor.Parameters.Add(new ParameterDefinition(m.TypeSystem.String));
            var attr = new CustomAttribute(ctor);
            foreach (string value in new[] { guid, name, "1.0.0" })
                attr.ConstructorArguments.Add(new CustomAttributeArgument(m.TypeSystem.String, value));
            plugin.CustomAttributes.Add(attr);
            m.Types.Add(plugin);
        }
        if (variant > 0)
            m.Types.Add(new TypeDefinition(name, "Adapted" + variant, Mono.Cecil.TypeAttributes.Class, m.TypeSystem.Object));
        if (reference != null)
            m.AssemblyReferences.Add(new AssemblyNameReference(reference, new Version(1, 0, 0, 0)));
        foreach ((string key, string value) in metadata ?? Array.Empty<(string, string)>())
        {
            MethodReference meta = m.ImportReference(typeof(AssemblyMetadataAttribute).GetConstructor(new[] { typeof(string), typeof(string) }));
            var attr = new CustomAttribute(meta);
            attr.ConstructorArguments.Add(new CustomAttributeArgument(m.TypeSystem.String, key));
            attr.ConstructorArguments.Add(new CustomAttributeArgument(m.TypeSystem.String, value));
            asm.CustomAttributes.Add(attr);
        }
        asm.Write(path);
    }
}

/// <summary>The stand-in preparer: what it does is set by each check.</summary>
public sealed class KeelTestPreparer
{
    public static Action<IReadOnlyDictionary<string, object>> OnBegin = _ => { };
    public static Func<IReadOnlyDictionary<string, object>, IReadOnlyDictionary<string, object>> OnPrepare = _ => null;
    public static IReadOnlyDictionary<string, object> LastPass;
    public static readonly System.Collections.Concurrent.ConcurrentBag<string> Asked = new();

    public void BeginPass(IReadOnlyDictionary<string, object> pass)
    {
        LastPass = pass;
        OnBegin(pass);
    }

    public IReadOnlyDictionary<string, object> Prepare(IReadOnlyDictionary<string, object> dll)
    {
        Asked.Add(Path.GetFileName((string)dll["OriginalPath"]));
        return OnPrepare(dll);
    }
}
