using System.Collections.Generic;
using System.Linq;
using SeaPowerKeel.Crash;
using Xunit;

namespace SeaPowerKeel.Tests.Crash;

public class CrashTextTests
{
    // A forced crash: Keel's catcher frame is on top, then the engine's ForceCrash, then the mod's frames; it surfaces in KERNELBASE.dll.
    private const string ForcedCrash =
        "Crash: access violation (0xC0000005) in KERNELBASE.dll\n" +
        "  at SeaPowerKeel.Crash.CrashCatcher.Compose (IntPtr p)\n" +
        "  at UnityEngine.Diagnostics.Utils.ForceCrash (Int32 c)\n" +
        "  at BetaMod.Hooks.Boom ()\n" +
        "  at AlphaMod.Other.Run ()";

    // Issue keel-findobject-blame: a crash inside Unity's object search is not the caller's fault.
    private const string SearchOnTop =
        "Crash: access violation (0xC0000005) in UnityPlayer.dll\nFile: 900\tC:/x/workshop/content/1286220/77/a.ini\n" +
        "0x01 (Mono JIT code) (wrapper managed-to-native) UnityEngine.Object:FindObjectsOfType (System.Type,bool)\n" +
        "0x02 (Mono JIT code) UnityEngine.Object:FindObjectOfType (System.Type)\n" +
        "0x03 (Mono JIT code) QuickStart.MenuRelabel:Update ()";

    // Hub group 43: Unity's breakpoint after a failed allocation is not the fault of the mod that asked for memory.
    private const string BreakInMod = "Crash: exception (0x80000003) in UnityPlayer.dll\n0x01 (Mono JIT code) SeaPowerTopo.OverlayRenderer:UploadMips ()";

    [Theory]
    [InlineData("Could not allocate memory: System out of memory!", true)]
    [InlineData("all fine", false)]
    public void A_breakpoint_is_out_of_memory_only_with_a_failed_allocation_in_the_log(string logLine, bool expected)
    {
        using var temp = new TempFolder();
        string log = temp.Write("Player.log", "loading\n" + logLine + "\n");

        Assert.Equal(expected, CrashText.OutOfMemory(BreakInMod, log));
    }

    [Fact]
    public void An_access_violation_is_never_out_of_memory()
    {
        using var temp = new TempFolder();
        string log = temp.Write("Player.log", "Could not allocate memory\n");

        Assert.False(CrashText.OutOfMemory(SearchOnTop, log));
    }

    [Fact]
    public void A_forced_crash_blames_the_mod_frame_after_ForceCrash()
    {
        int hit = CrashText.FirstHit(ForcedCrash, new[] { "AlphaMod", "BetaMod" });

        Assert.Equal(1, hit);
    }

    [Fact]
    public void A_forced_crash_with_only_engine_and_Keel_frames_blames_nobody()
    {
        string block = "Crash: access violation (0xC0000005) in KERNELBASE.dll\n  at SeaPowerKeel.Crash.CrashCatcher.Compose (IntPtr p)\n  at UnityEngine.Diagnostics.Utils.ForceCrash (Int32 c)";

        Assert.Equal(-1, CrashText.FirstHit(block, new[] { "BetaMod" }));
    }

    [Fact]
    public void The_native_form_of_a_frame_names_the_mod_highest_on_the_stack()
    {
        string block = "Crash!!!\n0x00 (Mono JIT code) BetaMod.Hooks:Prefix ()\n0x01 (Mono JIT code) AlphaMod.Other:Run ()";

        Assert.Equal(1, CrashText.FirstHit(block, new[] { "AlphaMod", "BetaMod" }));
        Assert.Equal(0, CrashText.FirstHit(block, new[] { "BetaMod", "AlphaMod" }));
    }

    [Fact]
    public void A_name_that_only_ends_like_a_root_is_another_mod()
    {
        Assert.Equal(-1, CrashText.FirstHit("Crash!!!\n0x00 (Mono JIT code) NotBetaMod.Hooks:Run ()", new[] { "BetaMod" }));
    }

    [Fact]
    public void A_line_that_is_no_frame_blames_nobody()
    {
        Assert.Equal(-1, CrashText.FirstHit("Crash!!!\nBetaMod.Hooks is mentioned but not a frame", new[] { "BetaMod" }));
    }

    [Fact]
    public void No_block_blames_nobody()
    {
        Assert.Equal(-1, CrashText.FirstHit(null, new[] { "BetaMod" }));
    }

    [Theory]
    [InlineData("  at BetaMod.Hooks.Run ()", true)]
    [InlineData("0x1 (Mono JIT code) BetaMod.Hooks:Run ()", true)]
    [InlineData("(wrapper dynamic-method) BetaMod.Hooks:Run ()", true)]
    [InlineData("Crash: access violation (0xC0000005) in UnityPlayer.dll", false)]
    [InlineData("File: 900\tC:/x/a.ini", false)]
    [InlineData("", false)]
    public void Managed_frames_are_told_by_their_form(string line, bool expected)
    {
        Assert.Equal(expected, CrashText.IsManagedFrame(line));
    }

    [Fact]
    public void FrameCode_strips_address_jit_mark_and_wrapper()
    {
        string code = CrashText.FrameCode("0x1 (Mono JIT code) (wrapper managed-to-native) UnityEngine.Object:FindObjectsOfType (System.Type)");

        Assert.Equal("UnityEngine.Object:FindObjectsOfType (System.Type)", code);
    }

    [Fact]
    public void FrameCode_strips_the_at_of_the_managed_form()
    {
        Assert.Equal("A.B.C ()", CrashText.FrameCode("   at A.B.C ()"));
    }

    [Theory]
    [InlineData("A.B x", "A", true)]
    [InlineData("0x1 A.B:C ()", "A", true)]
    [InlineData("0x1 XA.B:C ()", "A", false)]
    [InlineData("0x1 Other.A.B:C ()", "A", false)]
    [InlineData("0x1 A_A.B:C ()", "A", false)]
    [InlineData("A", "A", false)]
    public void HasRoot_matches_a_whole_namespace_root_only(string line, string root, bool expected)
    {
        Assert.Equal(expected, CrashText.HasRoot(line, root));
    }

    [Fact]
    public void A_crash_inside_the_object_search_is_told_and_names_no_mod()
    {
        Assert.True(CrashText.InObjectSearch(SearchOnTop));
        Assert.Equal(-1, CrashText.FirstHit(SearchOnTop, new[] { "QuickStart" }));
    }

    [Fact]
    public void A_crash_inside_the_object_search_names_no_pack_either()
    {
        bool found = CrashText.LastPack(SearchOnTop, out string folder, out _);

        Assert.False(found);
        Assert.Null(folder);
    }

    [Theory]
    [InlineData("FindObjectOfType")]
    [InlineData("FindObjectsOfType")]
    [InlineData("FindObjectsByType")]
    [InlineData("FindAnyObjectByType")]
    [InlineData("FindFirstObjectByType")]
    [InlineData("FindObjectsOfTypeAll")]
    public void Every_search_call_counts_as_the_object_search(string call)
    {
        string block = $"Crash: x\n0x01 (Mono JIT code) UnityEngine.Object:{call} (System.Type)\n0x02 (Mono JIT code) QuickStart.A:Run ()";

        Assert.True(CrashText.InObjectSearch(block));
    }

    [Fact]
    public void Another_Unity_call_on_top_still_blames_the_mod_below_it()
    {
        string block = "Crash: x\n0x01 (Mono JIT code) UnityEngine.Object:Destroy (UnityEngine.Object)\n0x02 (Mono JIT code) QuickStart.MenuRelabel:Update ()";

        Assert.False(CrashText.InObjectSearch(block));
        Assert.Equal(0, CrashText.FirstHit(block, new[] { "QuickStart" }));
    }

    [Fact]
    public void A_search_below_the_mods_own_frame_does_not_clear_the_mod()
    {
        string block = "Crash: x\n0x01 (Mono JIT code) QuickStart.Broken:Run ()\n0x02 (Mono JIT code) UnityEngine.Object:FindObjectOfType (System.Type)";

        Assert.False(CrashText.InObjectSearch(block));
    }

    [Fact]
    public void The_managed_at_form_is_read_for_the_object_search()
    {
        string block = "  at UnityEngine.Object.FindObjectOfType (System.Type type) [0x00000]\n  at SeaPowerKeel.GameState.Find (System.Type type)";

        Assert.True(CrashText.InObjectSearch(block));
    }

    [Fact]
    public void No_block_is_no_object_search()
    {
        Assert.False(CrashText.InObjectSearch(null));
    }

    [Theory]
    [InlineData(@"C:\Steam\steamapps\workshop\content\1286220\123\vessels\a.ini", "123")]
    [InlineData(@"E:\G\Sea Power_Data\StreamingAssets\MyPack\vessels\a.ini", "MyPack")]
    [InlineData(@"E:\G\Sea Power_Data\StreamingAssets\original\vessels\a.ini", null)]
    [InlineData(@"E:\G\Sea Power_Data\StreamingAssets\user\a.ini", null)]
    [InlineData(@"E:\G\Sea Power_Data\StreamingAssets\EntityScenes\a.ini", null)]
    [InlineData(@"E:\G\Sea Power_Data\StreamingAssets\SeaPowerKeel\x.ini", null)]
    [InlineData(@"E:\G\Sea Power_Data\StreamingAssets\seapowerkeel\x.ini", null)]
    [InlineData(@"C:\Steam\steamapps\workshop\content\1286220\3835527459\a.ini", null)]
    [InlineData(@"C:\Steam\steamapps\workshop\content\1286220\3832006068\a.ini", null)]
    [InlineData(@"C:\Steam\steamapps\workshop\content\999\123\a.ini", null)]
    [InlineData(@"C:\Steam\steamapps\workshop\content\1286220\123", null)]
    public void PackOf_names_the_mod_folder_a_path_lies_in(string path, string expected)
    {
        Assert.Equal(expected, CrashText.PackOf(path));
    }

    [Fact]
    public void LastPack_names_a_mod_file_opened_shortly_before_the_crash()
    {
        string block = "Crash: x\nFile: 900\tE:/G/StreamingAssets/original/a.ini\nFile: 1200\tC:/x/workshop/content/1286220/77/plan_j-35.ini";

        bool found = CrashText.LastPack(block, out string folder, out string path);

        Assert.True(found);
        Assert.Equal("77", folder);
        Assert.EndsWith("plan_j-35.ini", path);
    }

    [Theory]
    [InlineData("Crash: x\nFile: 60000\tC:/x/workshop/content/1286220/77/a.ini")]
    [InlineData("Crash: x\nFile: -5\tC:/x/workshop/content/1286220/77/a.ini")]
    [InlineData("Crash: x\nFile: soon\tC:/x/workshop/content/1286220/77/a.ini")]
    [InlineData("Crash: x\nFile: 900")]
    public void LastPack_ignores_a_file_line_that_is_too_old_or_unreadable(string block)
    {
        Assert.False(CrashText.LastPack(block, out _, out _));
    }

    [Fact]
    public void CrashBlock_starts_at_the_line_of_the_crash_marker()
    {
        string block = CrashText.CrashBlock("before\r\nCrash!!!\r\n0x00 (Mono JIT code) BetaMod.Hooks:Prefix ()");

        Assert.StartsWith("Crash!!!", block);
        Assert.DoesNotContain("\r", block);
    }

    [Theory]
    [InlineData("all fine\nno problem")]
    [InlineData("")]
    [InlineData(null)]
    public void CrashBlock_is_null_when_the_log_shows_no_crash(string log)
    {
        Assert.Null(CrashText.CrashBlock(log));
    }

    [Fact]
    public void CrashBlock_is_cut_after_400_lines()
    {
        string log = "Crash!!!\n" + string.Join("\n", Enumerable.Repeat("line", 1000));

        Assert.Equal(400, CrashText.CrashBlock(log).Split('\n').Length);
    }

    [Fact]
    public void CrashLine_gives_what_the_catcher_wrote_first()
    {
        Assert.Equal("access violation (0xC0000005) in KERNELBASE.dll", CrashText.CrashLine(ForcedCrash));
    }

    [Fact]
    public void CrashLine_is_null_for_a_block_that_is_not_the_catchers()
    {
        Assert.Null(CrashText.CrashLine("Crash!!!"));
        Assert.Null(CrashText.CrashLine(null));
    }

    [Fact]
    public void A_journal_without_a_quit_mark_is_unclean_and_keeps_the_open_step()
    {
        CrashText.Journal journal = CrashText.ReadJournal(new[] { "session\tx", "load\ta", "start\tb" });

        Assert.True(journal.Unclean);
        Assert.Equal("start", journal.Step);
        Assert.Equal("b", journal.Guid);
    }

    [Fact]
    public void A_done_mark_closes_the_step()
    {
        CrashText.Journal journal = CrashText.ReadJournal(new[] { "session\tx", "start\tb", "done\t", "scene\tmission" });

        Assert.True(journal.Unclean);
        Assert.Null(journal.Step);
        Assert.Equal("mission", journal.Scene);
    }

    [Fact]
    public void A_quit_mark_makes_the_session_clean_and_forgets_the_step()
    {
        CrashText.Journal journal = CrashText.ReadJournal(new[] { "session\tx", "start\tb", "quit\t" });

        Assert.False(journal.Unclean);
        Assert.Null(journal.Step);
        Assert.Null(journal.Guid);
    }

    [Fact]
    public void An_empty_journal_is_not_unclean()
    {
        Assert.False(CrashText.ReadJournal(new List<string>()).Unclean);
    }

    [Fact]
    public void The_crash_file_says_what_Keel_was_doing_and_holds_the_record()
    {
        var journal = new CrashText.Journal { Began = "2026-11-18 10:00:00", Step = "start", Guid = "b", Scene = "Menu" };

        string text = CrashText.CrashFileText(journal, ForcedCrash);

        Assert.Contains("at the 'start' step of b", text);
        Assert.Contains("last scene: Menu", text);
        Assert.Contains("ForceCrash", text);
    }

    [Fact]
    public void The_crash_file_without_a_record_says_so()
    {
        string text = CrashText.CrashFileText(new CrashText.Journal(), null);

        Assert.Contains("No crash record", text);
        Assert.Contains("not loading or starting a mod", text);
    }

    [Fact]
    public void A_log_that_ends_with_the_shutdown_line_ended_normally()
    {
        using var dir = new TempFolder();
        string shut = dir.Write("shut.log", "x\n" + CrashText.ShutdownLine + ".\n");
        string cut = dir.Write("cut.log", "x\nMod started\n");

        Assert.True(CrashText.LogEndedNormally(shut));
        Assert.False(CrashText.LogEndedNormally(cut));
        Assert.False(CrashText.LogEndedNormally(dir.Path + "\\none.log"));
    }

    [Fact]
    public void A_shutdown_line_far_from_the_end_does_not_count()
    {
        using var dir = new TempFolder();
        string log = dir.Write("old.log", CrashText.ShutdownLine + "\n" + new string('x', 5000));

        Assert.False(CrashText.LogEndedNormally(log));
    }

    [Fact]
    public void A_session_without_crash_record_that_shut_down_is_closed_normally()
    {
        using var dir = new TempFolder();
        string log = dir.Write("p.log", "x\n" + CrashText.ShutdownLine + "\n");

        Assert.True(CrashText.ClosedNormally("", log));
    }

    [Fact]
    public void A_caught_stack_or_a_crash_in_the_log_is_not_a_normal_close()
    {
        using var dir = new TempFolder();
        string crashed = dir.Write("c.log", "Crash!!!\n" + CrashText.ShutdownLine + "\n");
        string clean = dir.Write("p.log", CrashText.ShutdownLine + "\n");

        Assert.False(CrashText.ClosedNormally("Crash: x", clean));
        Assert.False(CrashText.ClosedNormally("", crashed));
    }

    [Fact]
    public void ModName_prefers_the_info_ini_name_and_falls_back_to_the_folder()
    {
        using var dir = new TempFolder();
        string named = dir.Folder("named");
        dir.Write("named\\_info.ini", "[Info]\nName=  Pretty Mod \n");
        string plain = dir.Folder("plain");

        Assert.Equal("Pretty Mod", CrashText.ModName(named));
        Assert.Equal("plain", CrashText.ModName(plain + "\\"));
    }

    [Fact]
    public void PreparingHelper_reads_the_running_line_and_is_null_without_the_file()
    {
        using var dir = new TempFolder();
        Assert.Null(CrashText.PreparingHelper(dir.Path));

        dir.Write(KeelNames.PrepareFile, "done\told.dll\t5\nrunning\tHelper.dll\t7\n");

        Assert.Equal("Helper.dll", CrashText.PreparingHelper(dir.Path));
    }
}
