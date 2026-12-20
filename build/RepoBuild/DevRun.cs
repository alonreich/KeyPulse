using System.Diagnostics;

namespace RepoBuild;

internal static class DevRun
{
    public static int Run(string root, Config cfg)
    {
        string runDir = Path.Combine(root, ".dev-run");
        Directory.CreateDirectory(runDir);
        using var log = new Log(Path.Combine(runDir, "dev.log"));
        try
        {
            DevRunConfig dev = cfg.DevRun ?? throw new BlockedException("DEV RUN BLOCKED - build\\app.json has no devRun section", ["Add a devRun section (project, exe) to build\\app.json."]);
            var ctx = new Context { Root = root, Config = cfg, Dev = true, DevRun = true, Version = Versioning.Dev(cfg.Scheme, DateTime.UtcNow) };
            Steps.Run(cfg.Checks.Where(s => s.When == "devrun" || (s.Raw.TryGetProperty("devRun", out var d) && d.GetBoolean())).Select(s => s.When == "devrun" ? s : new Step(s.Raw) ), ctx, log);
            if (dev.Command.Length > 0)
            {
                string devHome = Environment.ExpandEnvironmentVariables(dev.Home);
                Directory.CreateDirectory(devHome);
                var cmd = new ProcessStartInfo(dev.Command[0]) { WorkingDirectory = root, UseShellExecute = false };
                foreach (string a in dev.Command.Skip(1)) cmd.ArgumentList.Add(a.Replace("{devHome}", devHome, StringComparison.Ordinal).Replace("{repo}", root, StringComparison.Ordinal));
                foreach ((string k, string v) in dev.Env)
                    cmd.EnvironmentVariables[k] = Environment.ExpandEnvironmentVariables(v.Replace("{devHome}", devHome, StringComparison.Ordinal).Replace("{repo}", root, StringComparison.Ordinal));
                log.Success($"[DEV] Starting {string.Join(' ', dev.Command)} (sandbox: {dev.Home})...");
                using Process started = Process.Start(cmd)!;
                if (!dev.Wait) return 0;
                started.WaitForExit();
                return started.ExitCode;
            }
            if (dev.Project is null || dev.Exe is null) throw new BlockedException("DEV RUN BLOCKED - devRun needs project and exe, or run", ["Add devRun.project and devRun.exe (a .NET app) or devRun.run (a command) to build\\app.json."]);
            Steps.CloseRepoProcesses(root, log);
            string app = Path.Combine(runDir, "app");
            string[] publish = ["build", Path.Combine(root, dev.Project), "-c", dev.Configuration, "-o", app, "-nologo", "-v", "m", "-p:PublishAot=false"];
            if (Cli.Stream("dotnet", publish, log) != 0)
            {
                log.Warn("[DEV] The incremental build failed. Retrying once from a clean .dev-run folder (settings are kept)...");
                Steps.Delete(app);
                if (Cli.Stream("dotnet", publish, log) != 0)
                    throw new BlockedException("DEV RUN BLOCKED - the app did not build", ["Scroll up for the first error, fix it, then run dev.cmd again. No app was launched."]);
            }
            string exe = Path.Combine(app, dev.Exe);
            if (!File.Exists(exe)) throw new BlockedException("DEV RUN BLOCKED - the program was not produced", [$"{dev.Exe} is missing in .dev-run\\app."]);
            string home = Environment.ExpandEnvironmentVariables(dev.Home);
            Directory.CreateDirectory(home);
            var info = new ProcessStartInfo(exe) { WorkingDirectory = app, UseShellExecute = false };
            foreach (string a in dev.Args) info.ArgumentList.Add(a.Replace("{devHome}", home, StringComparison.Ordinal));
            foreach ((string k, string v) in dev.Env)
                info.EnvironmentVariables[k] = Environment.ExpandEnvironmentVariables(v.Replace("{devHome}", home, StringComparison.Ordinal).Replace("{repo}", root, StringComparison.Ordinal));
            log.Success($"[DEV] Launching {dev.Exe} from .dev-run\\app (sandbox: {dev.Home})...");
            using Process p = Process.Start(info)!;
            if (!dev.Wait) return 0;
            p.WaitForExit();
            return p.ExitCode;
        }
        catch (BlockedException b)
        {
            log.Blocked(b.Message, b.Reasons);
            return 1;
        }
        catch (StepFailed f)
        {
            log.Blocked("DEV RUN BLOCKED", [f.Message]);
            return 1;
        }
    }
}
