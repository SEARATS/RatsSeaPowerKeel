using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using UnityEngine;
using SeaPowerKeel.AcBridge;
using SeaPowerKeel.Discovery;
using SeaPowerKeel.Reporting;
using SeaPowerKeel.Running;
using SeaPowerKeel.Startup;

namespace SeaPowerKeel;

// KeelHost and the other loaders: the crash watcher, the takeover patcher, Anchor Chain.
internal sealed partial class KeelHost
{
    // The window a player sees when the game dies has to come from outside the game.
    private void StartWatcher()
    {
        try
        {
            string exe = Path.Combine(Path.GetDirectoryName(OwnPath) ?? "", "KeelWatcher.exe");
            if (!File.Exists(exe))
            {
                log.LogWarning($"No crash window this session: {exe} is missing.");
                return;
            }
            string game = Process.GetCurrentProcess().MainModule?.FileName ?? "";
            Process.Start(new ProcessStartInfo(exe, $"{Process.GetCurrentProcess().Id} \"{Paths.BepInExRootPath}\" \"{game}\"") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
        }
        catch (Exception ex)
        {
            log.LogWarning($"No crash window this session: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // The takeover patcher comes with Keel and is kept current by Keel: players never copy it by hand. What it did this start is
    // in BepInEx\Keel-takeover.txt (only a record written by this game process counts).
    private void InstallTakeover()
    {
        try
        {
            takeoverInstall = Takeover.Install(Path.Combine(Path.GetDirectoryName(OwnPath) ?? "", Takeover.PatcherFile), Paths.PatcherPluginPath);
            if (takeoverInstall is "installed" or "updated")
                log.LogInfo($"Takeover patcher {takeoverInstall} in {Paths.PatcherPluginPath}: it works from the next start.");
            else if (takeoverInstall != "current")
                log.LogWarning($"Takeover patcher not installed: {takeoverInstall}.");
        }
        catch (Exception ex)
        {
            takeoverInstall = ex.Message;
            log.LogWarning($"Takeover patcher not installed: {ex.Message}");
        }
        Takeover.Record r = Takeover.Record.Read(Path.Combine(Paths.BepInExRootPath, Takeover.RecordFile));
        DateTime started = DateTime.UtcNow;
        try
        {
            started = Process.GetCurrentProcess().StartTime.ToUniversalTime();
        }
        catch (Exception)
        {
            // keep now: an older record then never counts
        }
        takeoverRecord = r != null && r.WrittenUtc >= started.AddSeconds(-KeelNames.TimeSlackSeconds) ? r : null;
        if (takeoverRecord != null)
        {
            foreach (Takeover.Blocked b in takeoverRecord.Kept)
                log.LogInfo($"Takeover: {b.Name} ({b.File}) was kept from starting; Keel runs its mods.");
            if (takeoverRecord.Error != null)
                log.LogWarning($"Takeover did not work this start: {takeoverRecord.Error}");
        }
    }

    // Another loader is running although Keel is on: say why and what happens next.
    private string OtherLoaderNote(string other)
    {
        if (!takeOver.Value)
            return $"{other} is running: its mods are left to it, because TakeOver is off in Keel's settings.";
        if (takeoverRecord?.Error != null)
            return $"{other} is running: its mods are left to it. Keel's takeover did not work this start ({takeoverRecord.Error}); please send a report.";
        if (takeoverRecord == null && takeoverInstall is "installed" or "updated")
        {
            restartForTakeover = true;
            return $"{other} is running: this time its mods are left to it, so nothing starts twice. Keel has now set up its takeover: " +
                   "restart the game once, and from then on Keel runs every mod.";
        }
        if (takeoverRecord == null)
            return $"{other} is running: its mods are left to it. Keel could not set up its takeover ({takeoverInstall}). " +
                   "Close the game and run KeelSetup.exe from Keel's Workshop folder.";
        return $"{other} is running: its mods are left to it ({takeoverRecord.Off ?? "the takeover did not catch it"}).";
    }

    private void RuleAnchorChain(List<ModFolder> enabled, Runner runner)
    {
        List<PluginEntry> acMods = Keel.Plugins.Where(p => p.Kind == PluginKind.AnchorChain && p.State == PluginState.Pending).ToList();
        if (takeoverRecord?.Kept.Count > 0 && !notes.Any(n => n.StartsWith("Takeover:")))
            notes.Add("Takeover: " + string.Join(", ", takeoverRecord.Kept.Select(b => b.Name).Distinct()) +
                      " is installed but was kept from starting, so Keel runs every mod. Its files are untouched: switch Keel off in the Mods menu to use it again.");
        if (acMods.Count == 0)
            return;
        if (runner.AnchorChainRunning())
        {
            foreach (PluginEntry p in acMods)
                p.Stop(PluginState.LeftToAnchorChain, $"{runner.OtherLoader()} is running and starts this mod.");
            notes.Add(OtherLoaderNote(runner.OtherLoader()));
            return;
        }
        if (!loadAcMods.Value)
        {
            foreach (PluginEntry p in acMods)
                p.Stop(PluginState.Skipped, "An Anchor Chain mod; Keel's AnchorChainMods setting is off and Anchor Chain is not running.");
            return;
        }
        string acDll = enabled.SelectMany(f => ModFolders.FindFile(f.Path, "AnchorChain.dll")).FirstOrDefault() ?? BundledAnchorChain();
        if (acDll == null)
        {
            foreach (PluginEntry p in acMods)
                p.Stop(PluginState.NotStarted,
                       "An Anchor Chain mod, but Keel's copy of Anchor Chain's library is missing from its folder: verify Keel's files on the Workshop (unsubscribe and subscribe again).");
            return;
        }
        runner.AnchorChainDll = acDll;
        // A preloader the takeover kept from starting is still a file in BepInEx\plugins, where BepInEx's own resolver would find
        // it for Anchor Chain's library (Alpine's is named the same and is not Anchor Chain's): Keel's stand-in is loaded first.
        if (takeoverRecord?.Kept.Any(b => Path.GetFileName(b.File).Equals(KeelNames.AnchorChainPreloaderFile, StringComparison.OrdinalIgnoreCase)) == true)
            runner.UsePreloaderStandIn();
        string acNote = $"Keel starts the Anchor Chain mods itself (types from {acDll}).";
        if (!notes.Contains(acNote))
            notes.Add(acNote);          // a Mods menu reload runs this again: the note once (test 2026-11-12)
    }

    // Anchor Chain started after Keel's first look: its mods are its own from then on (never started twice).
    private bool LeaveToAnchorChain(Runner runner, HashSet<string> elsewhere, string when)
    {
        List<PluginEntry> mine = Keel.Plugins.Where(p => p.Kind == PluginKind.AnchorChain && p.State == PluginState.Pending).ToList();
        if (mine.Count == 0 || !runner.AnchorChainRunning())
            return false;
        foreach (PluginEntry p in mine)
        {
            p.Stop(PluginState.LeftToAnchorChain, $"{runner.OtherLoader()} is running and starts this mod.");
            elsewhere.Add(p.Guid);
        }
        Warn($"{runner.OtherLoader()} started {when}: its {mine.Count} mod(s) are left to it.");
        return true;
    }

    private void PrimeAnchorChainLoader(Runner runner, List<ModFolder> enabled, List<ModFolder> all, List<PluginEntry> order)
    {
        if (!order.Any(p => p.Kind == PluginKind.AnchorChain && p.State == PluginState.Pending))
            return;
        string streaming = GameState.StreamingAssets(out _);
        string why = runner.PrimeAnchorChainLoader(enabled.Concat(all.Except(enabled)).Select(f => f.Path), Path.Combine(streaming, AcConfig.ConfigFolder));
        if (why == null)
            log.LogInfo("AnchorChainLoader.FindFile now searches the mod folders (as under Anchor Chain).");
        else
            Warn("AnchorChainLoader.FindFile will find nothing, so mods that use it for files in other mods' folders (Sonar Audio Loader's fallback) cannot find them: " + why);
    }

    private void PrepareAcConfigs(List<ModFolder> enabled, List<ModFolder> all, List<PluginEntry> order)
    {
        List<PluginEntry> withConfig = order.Where(p => p.Kind == PluginKind.AnchorChain && p.UsesAcConfig && p.State == PluginState.Pending).ToList();
        if (withConfig.Count == 0)
            return;
        string streaming = GameState.StreamingAssets(out string how);
        var config = new AcConfig(GameState.IniHandlerType, Path.Combine(streaming, AcConfig.ConfigFolder),
                                  enabled.Concat(all.Except(enabled)).Select(f => f.Path),
                                  log.LogInfo, log.LogWarning, log.LogError);
        log.LogInfo($"[ACConfig] {withConfig.Count} mod(s) use config files; player files go to {config.ConfigDir} (from {how}).");
        if (config.MissingMembers.Count > 0)
            Warn("[ACConfig] This game build's IniHandler lacks: " + string.Join(", ", config.MissingMembers) + ". Keel handles it with a fallback (see the mods' warnings).");
        foreach (PluginEntry p in withConfig)
        {
            if (!config.Load(p, out string reason))
                p.Stop(PluginState.NotStarted, reason);
        }
    }

    // Anchor Chain's library (MIT), shipped with Keel so its mods run without the Anchor Chain item; a subscribed copy is preferred.
    private static string BundledAnchorChain()
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(Keel).Assembly.Location) ?? "", "lib", "AnchorChain.keel.bin");
        return System.IO.File.Exists(path) ? path : null;
    }
}
