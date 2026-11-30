using System;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using SeaPowerKeel.Discovery;

namespace SeaPowerKeel.Checks;

// Results are optional. A dispatch can take a completed check or do the normal check immediately.
internal class PreparedPreflight
{
    private class Candidate(string[] compatibility)
    {
        public string[] Compatibility { get; } = compatibility;
        public volatile Checked Ready;
        public volatile string Skipped;     // why the worker left it to the regular check (Take's state); null while it runs
    }

    private class Checked(string hash, Preflight.Result result)
    {
        public string Hash { get; } = hash;
        public Preflight.Result Result { get; } = result;
    }

    private readonly ConcurrentDictionary<string, Candidate> pending = new(StringComparer.OrdinalIgnoreCase);

    internal Task Completion { get; }

    internal PreparedPreflight(string managed, string core, string version, (string Dll, string[] Compatibility)[] files)
    {
        foreach (var (dll, compatibility) in files)
            pending.TryAdd(Key(dll), new Candidate(compatibility));
        Completion = Task.Run(() => Run(managed, core, version, files));
    }

    private void Run(string managed, string core, string version, (string Dll, string[] Compatibility)[] files)
    {
        try
        {
            using var preflight = new Preflight(managed, core);
            using var sha = SHA256.Create();
            foreach (var (dll, _) in files)
            {
                if (!pending.TryGetValue(Key(dll), out Candidate candidate))
                    continue;
                try
                {
                    // The method-history path handles declared mismatches, including its own result cache.
                    if (InfoVersion.Mismatch(candidate.Compatibility, version) != null)
                    {
                        candidate.Skipped = "declared another game version";
                        continue;
                    }
                    byte[] image = File.ReadAllBytes(dll);
                    Preflight.Result result = preflight.Check(dll, image);
                    if (result.PatchCheckIncomplete)
                        candidate.Skipped = "patch check incomplete";
                    else
                        candidate.Ready = new Checked(FileHash.Hex(sha.ComputeHash(image)), result);
                }
                catch (Exception ex)
                {
                    // The regular preflight reports unreadable or changed DLLs.
                    candidate.Skipped = "failed: " + ex.GetType().Name;
                }
            }
        }
        catch (Exception ex)
        {
            // With no worker results the regular preflight still checks every DLL.
            foreach (Candidate candidate in pending.Values)
                candidate.Skipped ??= "worker failed: " + ex.GetType().Name;
        }
    }

    /// <summary>
    /// The check made during the splash, or null. <paramref name="state"/> says what happened, for the log: "used", "changed since",
    /// "still running", the worker's reason to skip it, or "not asked" (no candidate, or the caller takes the method-history path).
    /// </summary>
    internal Preflight.Result Take(string dll, bool useResult, out string state)
    {
        if (!pending.TryRemove(Key(dll), out Candidate candidate) || !useResult)
        {
            state = "not asked";
            return null;
        }
        if (candidate.Ready is not Checked ready)
        {
            state = candidate.Skipped ?? "still running";
            return null;
        }
        bool same = ready.Hash == FileHash.Sha256(dll);
        state = same ? "used" : "changed since";
        return same ? ready.Result : null;
    }

    internal void Discard() => pending.Clear();

    // The early scan's paths come from usersettings.ini under Unity's "C:/.../StreamingAssets", the start's from the game's list with
    // backslashes: the same DLL under two spellings, so no splash check was ever used (test 2026-11-30). One spelling for both.
    private static string Key(string dll)
    {
        try
        {
            return Path.GetFullPath(dll);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return dll;
        }
    }
}
