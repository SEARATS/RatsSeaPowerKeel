using System;
using System.IO;

namespace SeaPowerKeel;

internal static class SetupCommand
{
    private const string Usage = "KeelSetup.exe install|status|restore [--game-dir <folder>]";

    public static int Run(string[] args)
    {
        if (args.Length == 1 && args[0] == "--help")
        {
            Console.WriteLine(Usage);
            return 0;
        }
        string command = args[0];
        if ((command != "status" && command != "install" && command != "restore") ||
            !(args.Length == 1 || (args.Length == 3 && args[1] == "--game-dir" && !string.IsNullOrWhiteSpace(args[2]))))
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        try
        {
            string path = args.Length == 3 ? args[2] : Program.FindGame();
            if (string.IsNullOrEmpty(path) || !File.Exists(Path.Combine(path, SetupCore.ExeName)))
                throw new IOException("Sea Power.exe was not found. Specify its folder with --game-dir.");

            var core = new SetupCore(Path.GetFullPath(path));
            if (command == "status")
            {
                Console.WriteLine("Game folder: " + Path.GetFullPath(path));
                Console.WriteLine("BepInEx installed: " + core.HasBepInEx);
                Console.WriteLine("Keel starter installed: " + core.HasStub);
                Console.WriteLine("Restore available: " + core.CanRestore);
                return 0;
            }
            if (Program.GameRunning)
                throw new IOException("Sea Power is running. Close it first.");
            if (command == "restore")
            {
                if (core.CanRestore)
                    core.Restore();
                Console.WriteLine("Restore complete.");
                return 0;
            }

            string problem = Program.PayloadProblem(!core.HasBepInEx);
            if (problem != null)
                throw new IOException(problem);
            byte[] zip = core.HasBepInEx ? Array.Empty<byte>() : Program.GetBepInExZip();
            if (Program.GameRunning)
                throw new IOException("Sea Power is running. Close it first.");
            foreach (string action in core.Install(File.ReadAllBytes(Program.StubFile), zip, File.ReadAllBytes(Program.PatcherFile)))
                Console.WriteLine(action);
            return 0;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
