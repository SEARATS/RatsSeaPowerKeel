using System.Linq;
using SeaPowerKeel.Crash;
using Xunit;

namespace SeaPowerKeel.Tests.Crash;

public class CrashJsonTests
{
    private const string Stack =
        "Crash: access violation (0xC0000005) in UnityPlayer.dll\n" +
        "  at SeaPowerKeel.Crash.CrashCatcher.Compose (IntPtr p)\n" +
        "  at UnityEngine.Diagnostics.Utils.ForceCrash (Int32 c)\n" +
        "  at BetaMod.Hooks.Boom ()\n" +
        "  at AlphaMod.Other.Run ()";

    [Fact]
    public void Keels_own_catcher_frames_are_left_out_of_the_frames()
    {
        var frames = CrashJson.Frames(Stack);

        Assert.Equal(new[] { "UnityEngine.Diagnostics.Utils.ForceCrash", "BetaMod.Hooks.Boom", "AlphaMod.Other.Run" }, frames);
    }

    [Fact]
    public void Frames_of_no_block_are_empty()
    {
        Assert.Empty(CrashJson.Frames(null));
    }

    [Fact]
    public void At_most_twenty_frames_are_kept()
    {
        string many = string.Join("\n", Enumerable.Range(0, 50).Select(i => $"  at M.T{i}.Run ()"));

        Assert.Equal(CrashJson.MaxFrames, CrashJson.Frames(many).Count);
    }

    [Theory]
    [InlineData("0x1 (Mono JIT code) [C:\\Users\\bob\\Mod.cs:12] BetaMod.Hooks:Prefix (int)", "BetaMod.Hooks.Prefix")]
    [InlineData("  at (wrapper dynamic-method) SeaPower.Unit.DMD<SeaPower.Unit::Update>(SeaPower.Unit)", "SeaPower.Unit.Update")]
    [InlineData("  at A.B.C (System.Int32 x) [0x00000]", "A.B.C")]
    public void A_frame_is_written_as_namespace_type_method(string line, string expected)
    {
        Assert.Equal(expected, CrashJson.Frame(line));
    }

    [Theory]
    [InlineData("  at C:\\Users\\bob\\x.dll")]
    [InlineData("  at /home/bob/x")]
    public void A_frame_that_could_carry_a_path_is_left_out(string line)
    {
        Assert.Null(CrashJson.Frame(line));
    }

    [Fact]
    public void A_native_crash_gives_module_and_code()
    {
        bool native = CrashJson.Native(Stack, out string module, out string code);

        Assert.True(native);
        Assert.Equal("UnityPlayer.dll", module);
        Assert.Equal("0xC0000005", code);
    }

    [Fact]
    public void A_module_with_a_path_or_a_space_is_unknown_so_no_path_leaves_the_machine()
    {
        CrashJson.Native("Crash: access violation (0xc0000005) in C:\\Users\\bob\\x.dll", out string module, out string code);

        Assert.Equal("unknown", module);
        Assert.Equal("0xC0000005", code);
    }

    [Fact]
    public void A_block_that_is_not_the_catchers_has_no_native_crash()
    {
        Assert.False(CrashJson.Native("Crash!!!\n0x00 (Mono JIT code) A.B:C ()", out _, out _));
    }

    [Theory]
    [InlineData("Unhandled Exception: System.NullReferenceException: Object reference not set\n  at A.B.C ()", "NullReferenceException")]
    [InlineData("InvalidOperationException: nope", "InvalidOperationException")]
    [InlineData("noise\nSystem.IO.IOException", "IOException")]
    public void A_managed_exception_is_named_by_its_type_only(string block, string expected)
    {
        Assert.Equal(expected, CrashJson.ExceptionType(block));
    }

    [Fact]
    public void A_native_crash_names_no_exception()
    {
        Assert.Null(CrashJson.ExceptionType(Stack));
        Assert.Null(CrashJson.ExceptionType(null));
    }

    [Fact]
    public void The_file_names_the_culprit_and_Keels_step()
    {
        var culprit = new CrashJson.Culprit { Name = "Beta", Guid = "b", Version = "1.0" };

        string json = CrashJson.Text(new CrashText.Journal { Step = "start", Scene = "MainMenu" }, Stack, culprit);

        Assert.Contains("\"schema\": 1", json);
        Assert.Equal("UnityPlayer.dll", CrashJson.Field(json, "module"));
        Assert.Equal("Beta", CrashJson.Field(json, "mod"));
        Assert.Equal("b", CrashJson.Field(json, "guid"));
        Assert.Equal("1.0", CrashJson.Field(json, "modVersion"));
        Assert.Equal("start", CrashJson.Field(json, "step"));
        Assert.Equal("MainMenu", CrashJson.Field(json, "scene"));
    }

    [Fact]
    public void Without_a_culprit_or_native_crash_those_fields_are_left_out()
    {
        string json = CrashJson.Text(new CrashText.Journal(), "InvalidOperationException: x\n  at A.B.C ()", null);

        Assert.Equal("InvalidOperationException", CrashJson.Field(json, "exception"));
        Assert.Equal("running", CrashJson.Field(json, "step"));
        Assert.DoesNotContain("\"mod\"", json);
        Assert.DoesNotContain("\"module\"", json);
        Assert.DoesNotContain("\"scene\"", json);
    }

    [Fact]
    public void No_record_still_gives_a_file_with_no_frames()
    {
        Assert.Contains("\"frames\": []", CrashJson.Text(new CrashText.Journal(), null, null));
    }

    [Fact]
    public void Quotes_and_newlines_in_a_field_survive_a_round_trip()
    {
        var culprit = new CrashJson.Culprit { Name = "Say \"hi\"\nthere\\" };

        string json = CrashJson.Text(new CrashText.Journal(), null, culprit);

        Assert.Equal("Say \"hi\"\nthere\\", CrashJson.Field(json, "mod"));
    }

    [Fact]
    public void Field_of_a_missing_key_or_no_json_is_null()
    {
        Assert.Null(CrashJson.Field("{ \"a\": \"b\" }", "c"));
        Assert.Null(CrashJson.Field(null, "a"));
    }

    [Theory]
    [InlineData("1.10", "1.9", true)]
    [InlineData("1.7.1", "1.7", true)]
    [InlineData("1.7.0", "1.7", false)]
    [InlineData("1.9", "1.10", false)]
    [InlineData("", "1.0", false)]
    [InlineData("1.0", null, false)]
    public void Newer_compares_versions_by_their_numbers(string a, string b, bool expected)
    {
        Assert.Equal(expected, CrashJson.Newer(a, b));
    }
}
