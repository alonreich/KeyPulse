namespace RepoBuild;

internal static class TestGate
{
    private const string Exe = "test-gate.exe";

    public static string? Find(string root)
    {
        if (Environment.GetEnvironmentVariable("TESTGATE") is "off" or "0" || Environment.GetEnvironmentVariable("CI") is { Length: > 0 }) return null;
        foreach (string dir in new[] { Path.Combine(root, "Compiled"), Path.Combine(root, "..", "Sanitization", "Compiled") })
            if (File.Exists(Path.Combine(dir, Exe))) return Path.GetFullPath(Path.Combine(dir, Exe));
        string drive = Path.GetPathRoot(Path.GetFullPath(root))!;
        try
        {
            foreach (string d in Directory.EnumerateDirectories(drive))
                if (File.Exists(Path.Combine(d, "Sanitization", "Compiled", Exe))) return Path.Combine(d, "Sanitization", "Compiled", Exe);
        }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    public static bool Run(Context ctx, Log log, string title)
    {
        if (Step.Ci || ctx.Config.Checks.Count == 0 || Find(ctx.Root) is not { } exe) return false;
        log.Info("[TESTS] Running the checks through test-gate: a small overlay on the second screen with Pause and Stop.");
        var args = new List<string> { "run", ctx.Root };
        if (!ctx.Dev) args.Add("--release");
        if (!Console.IsOutputRedirected) args.Add("--forever");
        int exit = Cli.Stream(exe, args, log, ctx.Root);
        switch (exit)
        {
            case 0:
                log.Success("[TESTS] Every check passed.");
                return true;
            case 1:
                throw new BlockedException(title, ["A check failed (the FAILED lines above say which test and why).", "Fix the cause, then run again."]);
            case 4:
                throw new BlockedException(title + " - THE USER STOPPED THE TESTS", ["The user pressed Stop on the test overlay. Do not run builds or tests again until they say so.", "Remind them at the end of the session that the tests have not been run."], 4);
            case 5:
                throw new BlockedException(title + " - THE TESTS ARE PAUSED OR STILL RUNNING", ["The PAUSED or WAITING line above says which: paused = frozen until the user presses Play; waiting = still running after 8 minutes (an agent's run; in a terminal it waits as long as needed).", "Run \"developer_tools\\Run_Tests.cmd wait\" until it ends, then run this build again. Do not start the tests again meanwhile."], 5);
            case 3:
                return false;
            default:
                throw new BlockedException(title, [$"test-gate could not run the checks (exit {exit}). Scroll up for the reason."]);
        }
    }
}
