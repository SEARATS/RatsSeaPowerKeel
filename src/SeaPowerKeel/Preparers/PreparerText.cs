using System.Collections.Generic;
using System.Linq;
using SeaPowerKeel.Discovery;

namespace SeaPowerKeel.Preparers;

/// <summary>
/// The texts of Keel's game message boxes about preparers (his rule 2026-11-30: facts, no prose). The top bar says Keel, so the text
/// does not. Kept apart from the UI so the self-test can read them.
/// </summary>
internal static class PreparerText
{
    public const string What = "A preparer is code in a mod pack that changes other mods' code before they load.";

    /// <summary>One preparer the player has not said yes to (this file): never trusted, or its file changed since.</summary>
    public sealed class Ask
    {
        public string Label, Sha256, TrustedSha256;     // TrustedSha256: null when it was never trusted
        public int Claimed, Held;                       // DLLs of this start it may replace; mods held until the player decides
        public bool FailClosed;
    }

    /// <summary>Before the mods start: Trust (0), Play without (1), Later (2).</summary>
    public static string Question(IList<Ask> asks)
    {
        bool changed = asks.All(a => a.TrustedSha256 != null);
        var lines = new List<string> { changed ? "Preparer changed since you trusted it" : "Preparer not trusted", What, "" };
        foreach (Ask a in asks)
        {
            lines.Add($"Preparer:  {a.Label}");
            if (a.TrustedSha256 != null)
                lines.Add($"Trusted:  SHA-256 {FileHash.Short(a.TrustedSha256)}");
            lines.Add($"{(a.TrustedSha256 != null ? "Now" : "File")}:  SHA-256 {FileHash.Short(a.Sha256)}");
            lines.Add($"Changes:  up to {a.Claimed} mod DLL(s)");
            if (a.FailClosed)
                lines.Add($"Held until you decide:  {a.Held} mod(s) (required by the pack)");
            lines.Add("");
        }
        lines.Add("Trust: allows this pack's changes to other mods' code. Asked again when its file changes.");
        lines.Add("Play without: mods start unchanged, this start only.");
        lines.Add("Later: nothing of the pack runs" + (asks.Any(a => a.FailClosed) ? "; the held mods stay held." : "."));
        return string.Join("\n", lines);
    }

    /// <summary>After the pass: what preparers changed or held. OK (0), Report (1).</summary>
    public static string After(string preparers, int modified, IList<(string mod, string why)> held, string stopped, int stoppedHeld = 0)
    {
        var lines = new List<string>
        {
            stopped != null ? "Mods held: a preparer did not run" : modified > 0 ? "Caution: modified mods running" : "Mods held by a preparer",
            What, "", $"Preparer:  {preparers}",
        };
        if (stopped != null)
        {
            lines.Add($"Reason:  {stopped}");
            lines.Add($"Held:  {stoppedHeld} mod(s) (required by the pack)");
        }
        if (modified > 0)
        {
            lines.Add($"Modified:  {modified} mod DLL(s)");
            lines.Add("Effect:  code changed by the pack, not by the mods' authors; may behave differently");
            lines.Add("Bugs:  report to the pack first");
        }
        if (held.Count > 0)
        {
            lines.Add($"Held:  {held.Count} mod(s)");
            lines.AddRange(held.Take(8).Select(h => $"   {h.mod}:  {h.why}"));
            if (held.Count > 8)
                lines.Add($"   and {held.Count - 8} more");
        }
        if (stopped != null)
            lines.Add(stopped.Contains("trusted") ? "To start them: Trust it in the report, or switch the pack off in the Mods menu." : "To start them: switch the pack off in the Mods menu.");
        lines.Add("");
        lines.Add("Full list: report (Ctrl+Shift+K).");
        return string.Join("\n", lines);
    }
}
