using SeaPowerKeel.Startup;
using Xunit;

namespace SeaPowerKeel.Tests.Startup;

public class GameStartTests
{
    private const string SteamExe = @"E:\Games\steamapps\common\Sea Power\Sea Power.exe";

    [Fact]
    public void A_Steam_install_on_Windows_starts_through_Steam_so_launch_options_apply()
    {
        string command = GameStart.Command(SteamExe, false, 4);

        Assert.StartsWith("/c timeout /t 4 /nobreak >nul & ", command);
        Assert.Contains(GameStart.SteamLink + "1286220", command);
    }

    [Fact]
    public void Under_Wine_the_game_is_started_directly_so_WINEDLLOVERRIDES_is_inherited()
    {
        string command = GameStart.Command(@"Z:\home\p\.steam\steam\steamapps\common\Sea Power\Sea Power.exe", true, 4);

        Assert.DoesNotContain(GameStart.SteamLink, command);
        Assert.Contains(@"""Z:\home\p\.steam\steam\steamapps\common\Sea Power\Sea Power.exe""", command);
    }

    [Fact]
    public void An_install_outside_Steam_starts_the_exe_in_its_own_folder()
    {
        string command = GameStart.Command(@"D:\SeaPower\Sea Power.exe", false, 4);

        Assert.DoesNotContain(GameStart.SteamLink, command);
        Assert.Contains(@"/d ""D:\SeaPower"" ""D:\SeaPower\Sea Power.exe""", command);
    }

    [Fact]
    public void Steam_folder_detection_ignores_slash_style_and_case()
    {
        string command = GameStart.Command("e:/games/STEAMAPPS/Common/Sea Power/Sea Power.exe", false, 1);

        Assert.Contains(GameStart.SteamLink, command);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void The_delay_is_the_wait_before_the_start(int seconds)
    {
        Assert.Contains($"timeout /t {seconds} /nobreak", GameStart.Command(SteamExe, false, seconds));
    }

    [Theory]
    [InlineData("DOORSTOP_INITIALIZED")]
    [InlineData("DOORSTOP_DISABLE")]
    [InlineData("doorstop_target_assembly")]
    public void Doorstop_variables_are_dropped_or_the_restarted_game_skips_BepInEx(string name)
    {
        Assert.True(GameStart.IsLoaderMark(name));
    }

    [Theory]
    [InlineData("WINEDLLOVERRIDES")]
    [InlineData("PATH")]
    [InlineData("MY_DOORSTOP_X")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_variables_are_kept(string name)
    {
        Assert.False(GameStart.IsLoaderMark(name));
    }
}
