using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System;
using SeaPowerKeel.Checks;
using SeaPowerKeel.CompatPacks;
using SeaPowerKeel.Reporting;
using SeaPowerKeel.Running;

namespace SeaPowerKeel.Crash;

/// <summary>
/// What Keel can do about a crash. A crash in native code (Unity, the graphics driver, a bad transpiler) ends the process, and no
/// code inside it can catch that. So Keel keeps a journal on disk of what it is doing (<c>Keel-session.txt</c>, handed to the
/// operating system at every step, so it survives the process dying), and the next start reads it: a game that did not quit
/// normally while Keel was loading or starting a mod names that mod, and the mod is held out from then on, so the game starts.
/// A crash later on is pinned on a mod when the mod's code is on the crash's stack in Unity's Player-prev.log.
/// Kept apart from Unity so it can be tested offline.
/// </summary>
internal sealed class CrashGuard
{
    private readonly string dir;
    private readonly string journalPath;
    private readonly string heldPath;
    private readonly string playerPrev;
    private FileStream journal;
    private readonly SemaphoreSlim journalGate = new(1, 1);

    public CrashText.Journal Previous { get; }

    /// <summary>One short line for the summary card, when the last game crashed.</summary>
    public string Short { get; private set; }

    /// <summary>A mod is being kept out in this game because of an earlier crash.</summary>
    public bool HeldActive { get; private set; }

    /// <summary>The report's button: every held mod runs again from the next start.</summary>
    public void ClearHeld()
    {
        try
        {
            File.Delete(heldPath);
        }
        catch (Exception)
        {
            // the list stays as it is
        }
    }

    public CrashGuard(string dir, string playerPrevLog)
    {
        this.dir = dir;
        playerPrev = playerPrevLog;
        journalPath = Path.Combine(dir, KeelNames.JournalFile);
        heldPath = Path.Combine(dir, KeelNames.HeldFile);
        Previous = CrashText.ReadJournal(CrashText.ReadLines(journalPath));
        KeepLastStack();
        try
        {
            journal = new FileStream(journalPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        }
        catch (Exception)
        {
            // no journal this session: the next start simply has nothing to say
        }
        Mark("session", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
    }

    // The catcher empties its file when it is installed, which is before this game's mods are known.
    private void KeepLastStack()
    {
        try
        {
            string stack = Path.Combine(dir, KeelNames.StackFile), kept = Path.Combine(dir, KeelNames.StackPrevFile);
            if (File.Exists(stack) && new FileInfo(stack).Length > 0)
                File.Copy(stack, kept, true);
            else if (File.Exists(kept))
                File.Delete(kept);
        }
        catch (Exception)
        {
            // then the next start has less to say
        }
    }

    /// <summary>One step, handed to the operating system at once. Never throws.</summary>
    public void Mark(string kind, string detail)
    {
        journalGate.Wait();
        try
        {
            if (journal == null) return;
            byte[] line = Encoding.UTF8.GetBytes(kind + "\t" + detail + Environment.NewLine);
            journal.Write(line, 0, line.Length);
            journal.Flush();
        }
        catch (Exception)
        {
            journal = null;
        }
        finally { journalGate.Release(); }
    }

    // The journal is flushed per line and lives for the whole session: a mod that wraps a per-frame call must not grow it
    // without end. Past the limits a scope still works but writes nothing; the crash report keeps only the last 32 anyway.
    internal int ActivitiesPerSecond = 20;
    internal int ActivitiesPerSession = 5000;
    private const int DetailChars = 200;
    private long activitySecond;
    private int activitiesThisSecond, activitiesThisSession;
    private bool activityLimitNoted;
    private readonly object activityLock = new();

    public IDisposable BeginActivity(ActivityContext context)
    {
        if (context == null || !TakeActivitySlot())
            return Keel.EmptyActivity.Instance;
        string token = System.Guid.NewGuid().ToString("N");
        string detail = context.Detail ?? "";
        if (detail.Length > DetailChars)
            detail = detail.Substring(0, DetailChars) + "...";
        Mark("activity", $"{token}\t{DateTime.UtcNow.Ticks}\t{Clean(context.Owner.Value)}\t{context.Kind}\t{Clean(detail)}");
        return new ActivityScope(this, token);
    }

    private bool TakeActivitySlot()
    {
        long second = DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond;
        bool take;
        lock (activityLock)
        {
            if (second != activitySecond)
            {
                activitySecond = second;
                activitiesThisSecond = 0;
            }
            take = activitiesThisSecond < ActivitiesPerSecond && activitiesThisSession < ActivitiesPerSession;
            if (take)
            {
                activitiesThisSecond++;
                activitiesThisSession++;
            }
            else if (activityLimitNoted)
                return false;
            activityLimitNoted |= !take;
        }
        if (!take)      // once per session, so the crash report says why the tail may be thin
            Mark("activity-limit", activitiesThisSession >= ActivitiesPerSession ? "session" : "second");
        return take;
    }

    private static string Clean(string value) => (value ?? "").Replace("\\", "\\\\")
        .Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");

    private class ActivityScope(CrashGuard owner, string token) : IDisposable
    {
        private int ended;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref ended, 1) == 0)
                owner.Mark("activity-end", $"{token}\t{DateTime.UtcNow.Ticks}");
        }
    }

    /// <summary>The first part of a mod's main class name, or null when that says nothing about whose code it is.</summary>
    internal static string RootOf(PluginEntry p) => RootOf(p.TypeName);

    /// <summary>The namespace root of a type name that marks its frames on a stack, or null for a shared or too short one.</summary>
    internal static string RootOf(string typeName)
    {
        if (string.IsNullOrEmpty(typeName))
            return null;
        int dot = typeName.IndexOf('.');
        string root = dot > 0 ? typeName.Substring(0, dot) : typeName;
        return root.Length > 2 && !Runner.SharedNamespaces.Contains(root) ? root : null;
    }

    /// <summary>The mod whose code is highest on the crash's stack, or null when only the game's and Unity's frames are there.</summary>
    internal static PluginEntry Blame(string crashBlock, IReadOnlyCollection<PluginEntry> plugins)
    {
        List<PluginEntry> named = Blamable(plugins);
        int hit = CrashText.FirstHit(crashBlock, named.Select(RootOf).ToList());
        return hit >= 0 ? named[hit] : null;
    }

    /// <summary>The mods a stack can be pinned on, in the order blame goes by.</summary>
    internal static List<PluginEntry> Blamable(IEnumerable<PluginEntry> plugins) => plugins.OrderBy(p => p.Order).Where(p => RootOf(p) != null).ToList();

    /// <summary>For the watcher, which runs outside the game: id, name, code root and version of every mod.</summary>
    public void WriteModsFile(IEnumerable<PluginEntry> plugins)
    {
        try
        {
            File.WriteAllLines(Path.Combine(dir, KeelNames.ModsFile), Blamable(plugins).Select(p => $"{p.Guid}\t{p.Display}\t{RootOf(p)}\t{p.Version}"));
        }
        catch (Exception)
        {
            // the watcher then names mods by their id, or not at all
        }
    }

    internal static string Stamp(string dll)
    {
        try
        {
            var f = new FileInfo(dll);
            return f.LastWriteTimeUtc.Ticks + ":" + f.Length;
        }
        catch (Exception)
        {
            return "";
        }
    }

    /// <summary>
    /// Reads what the last session left and acts on it: says what happened, and holds out the mod it can name (when <paramref name="hold"/>).
    /// A held mod stays out until its DLL changes (an update of the mod) or its line is removed from Keel-held.txt.
    /// </summary>
    public void Apply(IReadOnlyCollection<PluginEntry> plugins, bool hold, Action<string> note)
    {
        Dictionary<string, (string stamp, string reason)> held = ReadHeld();
        string caughtStack = Previous.Unclean ? CrashText.ReadAll(Path.Combine(dir, KeelNames.StackPrevFile)) : null;
        if (Previous.Unclean && CrashText.ClosedNormally(caughtStack, playerPrev))
        {
            // Only a line in the log (info): no notice on screen, no error - nothing went wrong (test 2026-11-18 found it as an error line).
            QuietNote = "The last game ended without Keel's quit mark, but Unity shut it down the normal way: no crash.";
            Previous.Unclean = false;
        }
        if (Previous.Unclean)
        {
            var keptOn = new HashSet<string>(CrashText.ReadLines(Path.Combine(dir, KeelNames.KeepFile)).Select(l => l.Trim()));
            PluginEntry culprit = Explain(plugins, caughtStack, note);
            if (culprit != null && hold && !keptOn.Contains(culprit.Guid))
                held[culprit.Guid] = (Stamp(culprit.Dll) + PreparedStamp(culprit.Guid), $"The last game ended unexpectedly {culpritHow}.");
            // A compat pack has no plugin of its own: its line is keyed by its id and bound to its file's SHA-256 (see HeldCompatPack).
            // The player's keep-on answer in the watcher's window covers it as it covers a mod.
            string compatPackKey = CrashText.CompatPackKeyPrefix + Previous.CompatPack;
            if (compatPackBlamed && hold && !keptOn.Contains(compatPackKey))
                held[compatPackKey] = (Previous.CompatPackSha256, "The last game ended unexpectedly while it was changing DLLs.");
        }
        else
        {
            // Keel-crash.txt describes the last unclean session only; after a clean one it would sit in the next report's bundle
            // as if it were that session's crash (issue keel-bundle-stale-files).
            foreach (string stale in new[] { KeelNames.CrashFile, KeelNames.CrashJsonFile })
                try { File.Delete(Path.Combine(dir, stale)); } catch (Exception) { /* it stays, it is dated */ }
        }
        try
        {
            File.Delete(Path.Combine(dir, KeelNames.KeepFile));
        }
        catch (Exception)
        {
            // only an answer to the last crash
        }
        SaveHeld(HoldOut(plugins, held, hold));
    }

    // The game ran out of memory: the mod on top of the stack only asked for memory at the wrong moment, so none is held.
    private PluginEntry OutOfMemoryCrash(string block, string where, Action<string> note)
    {
        WriteCrashFile(block, null);
        Short = "Last game ran out of memory";
        note($"The last game ran out of memory{where} ({CrashText.CrashLine(block)}). The code running at that moment is not the cause, so no mod is held. Details: {KeelNames.CrashFile}.");
        return null;
    }

    /// <summary>A line for the log at info level only (set by <see cref="Apply"/>), or null.</summary>
    public string QuietNote;

    private string culpritHow;      // how Explain pinned the crash on its culprit
    private bool compatPackBlamed;    // Explain pinned the crash on the compat pack of the journal's "prepare" mark

    // The crash in words (note, Short, Keel-crash.txt) and the mod it is pinned on: the one Keel was loading or starting, else the
    // one whose code is on the stack; null when Keel cannot tell.
    private PluginEntry Explain(IReadOnlyCollection<PluginEntry> plugins, string caughtStack, Action<string> note)
    {
        string block = !string.IsNullOrWhiteSpace(caughtStack) ? caughtStack : CrashText.CrashBlock(CrashText.ReadAll(playerPrev));
        string where = Previous.Scene != null ? $" (last scene: {Previous.Scene})" : "";
        if (BlameCompatPack(plugins, block, where, note))
            return null;
        PluginEntry culprit = Previous.Guid != null ? plugins.FirstOrDefault(p => p.Guid == Previous.Guid) : null;
        culpritHow = culprit == null ? null : Previous.Step == "load" ? "while Keel was loading it" : "while Keel was starting it";
        if (culprit == null && CrashText.OutOfMemory(block, playerPrev))
            return OutOfMemoryCrash(block, where, note);
        if (culprit == null)
        {
            culprit = Blame(block, plugins);
            culpritHow = "with its code on the crash's stack";
        }
        if (culprit == null && (Preparation.CrashedHelper ?? CrashText.PreparingHelper(dir)) is string helper)
            return PreparingCrash(block, where, helper, note);
        if (culprit != null && Previous.Prepared.TryGetValue(culprit.Guid, out var image))
            culpritHow = $"loaded as a copy changed by {image.by}, {culpritHow}";
        WriteCrashFile(block, culprit);
        if (culprit != null)
        {
            Short = $"Last game crashed: {culprit.Display}";
            note($"The last game did not end normally{where}: {culprit.Display} {culprit.Version} ({culpritHow}). Details: {KeelNames.CrashFile}.");
            return culprit;
        }
        UnknownCrash(block, where, note);
        return null;
    }

    // Inside a compat pack's call: the compat pack is the cause only when nothing else ran, or its code is on top of the stack (the game and
    // its running mods draw frames during a worker call). Otherwise the usual blame applies.
    private bool BlameCompatPack(IReadOnlyCollection<PluginEntry> plugins, string block, string where, Action<string> note)
    {
        compatPackBlamed = CrashText.OnCompatPack(Previous, block, Blamable(plugins).Select(RootOf).ToList());
        if (!compatPackBlamed)
            return false;
        WriteCrashFile(block, null);
        Short = $"Last game crashed: compat pack {Previous.CompatPack}";
        string stops = Previous.CompatPackFailClosed ? " The mods stay held while the pack is held (the pack requires it)." : "";
        note($"The last game did not end normally{where}, while the compat pack {Previous.CompatPack} was changing DLLs, so it is held until its file changes.{stops} Details: {KeelNames.CrashFile}.");
        return true;
    }

    // No mod to pin it on: what the log and the journal still say (a pack being loaded, a compat pack at work, recent activity).
    private void UnknownCrash(string block, string where, Action<string> note)
    {
        Short = "Last game crashed: cause unknown";
        string loading = "";
        if (CrashText.LastPack(block, out string packFolder, out string packFile))
        {
            Short = $"Last game crashed loading {Path.GetFileName(packFile)}";
            loading = $" It was loading {Path.GetFileName(packFile)} from mod folder {packFolder} just before.";
        }
        string detail = CrashText.CrashLine(block);
        string during = Previous.Step == "prepare"
            ? $" It happened while the compat pack {Previous.CompatPack} was working, but its code is not on the crash's stack, so Keel does not hold it."
            : "";
        note($"The last game did not end normally{where}, and Keel cannot tell for certain which mod did it{(detail != null ? $" ({detail})" : "")}.{during}{loading}{CrashText.ActivityHint(Previous)} Details: {KeelNames.CrashFile}.");
    }

    // The game ended while a mod's preparation DLL ran (Keel-prepare.txt): that step is the cause. Preparation holds the DLL itself
    // (when crashers are held out), so no plugin is returned to hold; the mod's plugin still starts.
    private PluginEntry PreparingCrash(string block, string where, string helper, Action<string> note)
    {
        string mod = CrashText.ModName(Path.GetDirectoryName(helper));
        WriteCrashFile(block, null);
        Short = $"Last game crashed: {mod} preparing startup data";
        note($"The last game did not end normally{where} while {mod} was preparing startup data ({Path.GetFileName(helper)}). Details: {KeelNames.CrashFile}.");
        return null;
    }

    private Dictionary<string, (string stamp, string reason)> ReadHeld()
    {
        var held = new Dictionary<string, (string stamp, string reason)>();
        foreach (string line in CrashText.ReadLines(heldPath))
        {
            string[] parts = line.Split('\t');
            if (parts.Length == 3)
                held[parts[0]] = (parts[1], parts[2]);
        }
        return held;
    }

    // The SHA-256 of the image a compat pack made for the mod in the last session, as the hold stamp carries it ("|" + hash), or "".
    private string PreparedStamp(string guid) => Previous.Prepared.TryGetValue(guid, out var image) ? "|" + image.sha256 : "";

    // Keeps the held mods out (when hold is on) and returns the lines of the hold list that stay. A mod held as a copy
    // is decided once the compat packs have run (HoldPrepared): only then is its image known.
    private List<string> HoldOut(IReadOnlyCollection<PluginEntry> plugins, Dictionary<string, (string stamp, string reason)> held, bool hold)
    {
        var keep = new List<string>();
        foreach (KeyValuePair<string, (string stamp, string reason)> h in held)
        {
            PluginEntry p = plugins.FirstOrDefault(x => x.Guid == h.Key);
            int bar = h.Value.stamp.IndexOf('|');
            if (p != null && Stamp(p.Dll) != (bar < 0 ? h.Value.stamp : h.Value.stamp.Substring(0, bar)))
                continue;   // the mod was updated: it gets another chance
            keep.Add($"{h.Key}\t{h.Value.stamp}\t{h.Value.reason}");   // with no mod (its folder is off for now) the hold stays too
            if (p != null && hold && p.State == PluginState.Pending && bar < 0)
                KeepOut(p, h.Value.reason);
        }
        return keep;
    }

    private void KeepOut(PluginEntry p, string reason)
    {
        p.Stop(PluginState.NotStarted, reason + " Keel keeps it out so the game starts, until the mod is updated. To try it anyway, use 'Let held mods run' in this window.");
        HeldActive = true;
    }

    /// <summary>
    /// After the compat packs: a mod held because its copy took the game down stays out while that same image is prepared
    /// again; a new image (a new compat pack release) releases it. Loaded as published this time, the line stays and the mod runs.
    /// </summary>
    public void HoldPrepared(IReadOnlyCollection<PluginEntry> plugins, bool hold)
    {
        Dictionary<string, (string stamp, string reason)> held = ReadHeld();
        bool changed = false;
        foreach (KeyValuePair<string, (string stamp, string reason)> h in held.ToList())
        {
            PluginEntry p = plugins.FirstOrDefault(x => x.Guid == h.Key);
            if (p == null || p.PreparedSha256 == null || h.Value.stamp.IndexOf('|') < 0)
                continue;
            if (Stamp(p.Dll) + "|" + p.PreparedSha256 != h.Value.stamp)
            {
                held.Remove(h.Key);
                changed = true;
            }
            else if (hold && p.State == PluginState.Pending)
                KeepOut(p, h.Value.reason);
        }
        if (changed)
            SaveHeld(Lines(held));
    }

    /// <summary>
    /// Why a compat pack is held after a crash in its call, or null. The hold is released (its line removed) when the compat pack's file
    /// is another one now; with <paramref name="hold"/> off it is only kept.
    /// </summary>
    public string HeldCompatPack(string id, string sha256, bool hold)
    {
        Dictionary<string, (string stamp, string reason)> held = ReadHeld();
        if (!held.TryGetValue(CompatPackPass.HeldKeyPrefix + id, out var h))
            return null;
        if (!string.Equals(h.stamp, sha256, StringComparison.OrdinalIgnoreCase))
        {
            held.Remove(CompatPackPass.HeldKeyPrefix + id);
            SaveHeld(Lines(held));
            return null;
        }
        if (!hold)
            return null;
        HeldActive = true;
        return h.reason + " Keel keeps it out until its file changes. To try it anyway, use 'Let held mods run' in the report window.";
    }

    private static List<string> Lines(Dictionary<string, (string stamp, string reason)> held) =>
        held.Select(h => $"{h.Key}\t{h.Value.stamp}\t{h.Value.reason}").ToList();

    private void SaveHeld(List<string> keep)
    {
        try
        {
            if (keep.Count > 0)
                File.WriteAllLines(heldPath, keep);
            else if (File.Exists(heldPath))
                File.Delete(heldPath);
        }
        catch (Exception)
        {
            // the hold list could not be saved: next start decides again from the journal
        }
    }

    // Keel-crash.txt for people and Keel-crash.json for the feedback board, the same crash in both.
    private void WriteCrashFile(string block, PluginEntry culprit)
    {
        var who = culprit == null ? null : new CrashJson.Culprit { Name = culprit.Display, Guid = culprit.Guid, Version = culprit.Version?.ToString() };
        try
        {
            File.WriteAllText(Path.Combine(dir, KeelNames.CrashFile), CrashText.CrashFileText(Previous, block));
            File.WriteAllText(Path.Combine(dir, KeelNames.CrashJsonFile), CrashJson.Text(Previous, block, who));
        }
        catch (Exception)
        {
            // only a convenience
        }
    }
}
