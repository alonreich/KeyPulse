using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace RepoBuild;

internal static class Program
{
    private static int Main(string[] args)
    {
        bool dev = args.Contains("--dev", StringComparer.OrdinalIgnoreCase);
        bool devRun = args.Contains("--dev-run", StringComparer.OrdinalIgnoreCase);
        bool checksOnly = args.Contains("--checks", StringComparer.OrdinalIgnoreCase);
        dev |= checksOnly;
        Step.Ci = checksOnly;
        try { Console.OutputEncoding = Encoding.UTF8; } catch (IOException) { }
        string root = FindRoot();
        Environment.CurrentDirectory = root;
        Cli.Root = root;
        Config cfg = Config.Load(root);
        if (devRun) return DevRun.Run(root, cfg);

        DateTime started = DateTime.Now;
        using var log = new Log(Path.Combine(root, "build.log"));
        var ctx = new Context { Root = root, Config = cfg, Dev = dev, Version = dev || checksOnly ? Versioning.Dev(cfg.Scheme, DateTime.UtcNow) : Versioning.Release(cfg.Scheme, DateTime.Now, Versioning.ExistingTags()) };
        ctx.Thumbprint = Signing.FindThumbprint(cfg, root);
        int exit;
        try
        {
            exit = checksOnly ? ChecksOnly(ctx, log) : dev ? DevBuild(ctx, log) : OfficialRelease(ctx, log);
        }
        catch (BlockedException b)
        {
            log.Blocked(b.Message, b.Reasons);
            exit = b.ExitCode;
        }
        catch (StepFailed f)
        {
            log.Blocked(dev ? "DEV BUILD FAILED" : "BUILD FAILED - nothing was published", [f.Message]);
            exit = 1;
        }
        catch (Exception ex)
        {
            log.Blocked("BUILD FAILED - unexpected error", [ex.ToString()]);
            exit = 1;
        }
        log.Info("Log file: .\\build.log (first line: OK / WARN / FAIL)");
        log.Close(exit, DateTime.Now - started, cfg.Name);
        return exit;
    }

    private static string FindRoot()
    {
        DirectoryInfo? dir = new(Environment.CurrentDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "build", "app.json"))) return dir.FullName;
            dir = dir.Parent;
        }
        dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "build", "app.json"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("build\\app.json was not found above the current folder.");
    }

    private static int DevBuild(Context ctx, Log log)
    {
        log.Section($"{ctx.Config.Name}: LOCAL BUILD {ctx.Version} (git and GitHub are not touched)");
        log.Info($"[VERSION] Dev build {ctx.Version}: ranks below every release, so it is never mistaken for one.");
        RunChecks(ctx, log, "DEV BUILD BLOCKED - nothing was built");
        BuildAll(ctx, log);
        log.Section("SUCCESS: local build completed.");
        foreach (string o in ctx.Config.Outputs) log.Success("  " + o);
        return 0;
    }

    private static int ChecksOnly(Context ctx, Log log)
    {
        log.Section($"{ctx.Config.Name}: CHECKS ONLY (CI: tests and checks of build\\app.json; nothing is built or published)");
        RunChecks(ctx, log, "CHECKS FAILED");
        log.Section("SUCCESS: every check passed.");
        return 0;
    }

    private static void RunChecks(Context ctx, Log log, string title)
    {
        if (TestGate.Run(ctx, log, title)) return;
        try { Steps.Run(ctx.Config.Checks, ctx, log); }
        catch (StepFailed f) { throw new BlockedException(title, [f.Message, "Fix the failing check (scroll up for the first error), then run again."]); }
    }

    private static void BuildAll(Context ctx, Log log)
    {
        log.Section($"BUILDING {ctx.Config.Name} {ctx.Version}");
        Steps.CloseRepoProcesses(ctx.Root, log);
        foreach (string c in ctx.Config.Clean) Steps.Delete(Steps.Inside(ctx.Root, c));
        Directory.CreateDirectory(Steps.Inside(ctx.Root, ctx.Config.OutputDir));
        Steps.Run(ctx.Config.Build, ctx, log);
        ValidateOutputs(ctx, log);
        PrivacyScan(ctx, log);
    }

    private static void ValidateOutputs(Context ctx, Log log)
    {
        string outDir = Steps.Inside(ctx.Root, ctx.Config.OutputDir);
        var exact = ctx.Config.Outputs.Where(o => !o.Contains('*') && !o.Contains('?')).Select(o => Steps.Inside(ctx.Root, Versioning.Expand(o, ctx))).ToList();
        var expected = new HashSet<string>(exact.Concat(ctx.Config.Outputs.Where(o => o.Contains('*') || o.Contains('?')).SelectMany(o => Steps.Glob(Versioning.Expand(o, ctx), ctx.Root))), StringComparer.OrdinalIgnoreCase);
        var missing = exact.Where(e => !File.Exists(e)).ToList();
        if (missing.Count > 0) throw new StepFailed("Expected output missing: " + string.Join(", ", missing.Select(m => Path.GetRelativePath(ctx.Root, m))));
        var assetsExact = ctx.Config.Assets.Where(a => !a.Contains('*') && !a.Contains('?')).Select(a => Steps.Inside(ctx.Root, Versioning.Expand(a, ctx))).ToList();
        expected.UnionWith(assetsExact.Where(File.Exists));
        expected.UnionWith(ctx.Config.Assets.Where(a => a.Contains('*') || a.Contains('?')).SelectMany(a => Steps.Glob(Versioning.Expand(a, ctx), ctx.Root)));
        var missingAssets = assetsExact.Where(a => !File.Exists(a)).ToList();
        if (missingAssets.Count > 0 && !ctx.Dev) throw new StepFailed("Release asset missing: " + string.Join(", ", missingAssets.Select(m => Path.GetRelativePath(ctx.Root, m))));
        foreach (string m in missingAssets) log.Warn($"[OUTPUT] Release asset not built (fine for a dev build, a release stops): {Path.GetRelativePath(ctx.Root, m)}");
        foreach (string entry in Directory.EnumerateFileSystemEntries(outDir))
        {
            if (expected.Contains(entry)) continue;
            Steps.Delete(entry);
            log.Info($"[OUTPUT] Removed stray {Path.GetFileName(entry)} from .\\{ctx.Config.OutputDir} (it holds only the deliverables).");
        }
        log.Success($"[OUTPUT] .\\{ctx.Config.OutputDir} holds exactly: {string.Join(", ", expected.Select(Path.GetFileName))}");
    }

    private static void PrivacyScan(Context ctx, Log log)
    {
        if (ctx.Config.PrivacyScan.Count == 0) return;
        var terms = new List<(string Kind, string Value)>();
        void Add(string kind, string? value)
        {
            string v = (value ?? string.Empty).Trim().Trim('"');
            if (v.Length < 4 || Regex.IsMatch(v, @"(?i)example|^dev[ -]?user$|^user\d*$|^(administrator|admin|owner|microsoft|windows user)$")) return;
            terms.Add((kind, v));
        }
        string user = Environment.UserName;
        if (user.Length >= 3) { Add("user profile path", "Users\\" + user); Add("user profile path", "Users/" + user); }
        Add("computer name", Environment.MachineName);
        Add("git name", Cli.Capture("git", "config", "--global", "user.name").Out);
        string mail = Cli.Capture("git", "config", "--global", "user.email").Out;
        Add("git e-mail", mail);
        Match nr = Regex.Match(mail, @"^(?:\d+\+)?([A-Za-z0-9-]+)@users\.noreply\.github\.com$");
        if (nr.Success) Add("GitHub user name", nr.Groups[1].Value);
        Match gh = Regex.Match(Cli.Git("remote", "get-url", "origin").Out, @"github\.com[:/]([^/]+)/");
        if (gh.Success) Add("GitHub user name", gh.Groups[1].Value);
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var nt = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                Add("registered owner", nt?.GetValue("RegisteredOwner") as string);
                Add("organisation", nt?.GetValue("RegisteredOrganization") as string);
            }
            catch (System.Security.SecurityException) { }
        }
        foreach (string pattern in ctx.Config.PrivacyScan)
        {
            foreach (string file in Steps.Glob(pattern, ctx.Root))
            {
                byte[] bytes = File.ReadAllBytes(file);
                string ascii = Encoding.Latin1.GetString(bytes);
                string wide = Encoding.Unicode.GetString(bytes);
                foreach ((string kind, string value) in terms)
                {
                    var rx = new Regex(@"(?<![A-Za-z0-9])" + Regex.Escape(value) + @"(?![A-Za-z0-9])", RegexOptions.IgnoreCase);
                    if (TextHit(rx, ascii) || TextHit(rx, wide))
                        throw new StepFailed($"[Privacy] {Path.GetFileName(file)} contains your {kind} (a build path, Company/Copyright field or URL). Not shipping it.");
                }
            }
        }
        log.Success($"[Privacy] The deliverables contain none of your {terms.Select(t => t.Kind).Distinct().Count()} kinds of identity.");
    }

    private static bool TextChar(char c) => c == '\0' || c is >= '\t' and <= '\r' || c is >= ' ' and <= '~';

    private static bool TextHit(Regex rx, string s)
    {
        foreach (Match m in rx.Matches(s))
        {
            int end = m.Index + m.Length;
            if (TextChar(m.Index > 0 ? s[m.Index - 1] : ' ') && TextChar(end < s.Length ? s[end] : ' ')) return true;
        }
        return false;
    }

    private static int OfficialRelease(Context ctx, Log log)
    {
        Config cfg = ctx.Config;
        log.Section($"{cfg.Name}: OFFICIAL RELEASE");
        if (cfg.Publish is "local" or "script" && Release.UnfinishedTag(log) is { } unfinished)
        {
            ctx.Version = unfinished.TrimStart('v');
            var resume = new Plan(ctx.Version, unfinished, Cli.Git("symbolic-ref", "--short", "HEAD").Out, Cli.Git("rev-parse", "HEAD").Out, ReleasedNotes(ctx, unfinished));
            foreach (string asset in cfg.Assets.SelectMany(a => Steps.Glob(Versioning.Expand(a, ctx), ctx.Root)))
            {
                string? pv = FileVersionInfo.GetVersionInfo(asset).ProductVersion?.Split('+')[0].Trim();
                if (asset.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && pv is { Length: > 0 } && pv != ctx.Version)
                    throw new BlockedException("RELEASE BLOCKED - the unfinished release cannot be finished", [$"{Path.GetFileName(asset)} is version {pv}, not {ctx.Version}: a later build replaced it.", "Fix: commit something new and run build.cmd again (it makes a new release)."]);
            }
            if (!(cfg.Publish == "script" ? Release.PublishWithScript(resume, ctx, log) : Release.Publish(resume, ctx, log))) return 2;
            log.Section($"SUCCESS: the unfinished release {unfinished} is now published.");
            return 0;
        }
        Plan plan = Release.Preflight(ctx, log);
        log.Banner($"Publishing {plan.Tag} from '{plan.Branch}' at {plan.BaseSha[..Math.Min(12, plan.BaseSha.Length)]}. Running build.cmd is the confirmation; there is no prompt.");
        RunChecks(ctx, log, "RELEASE BLOCKED - nothing was built, committed, tagged or published");
        if (!Release.TreeClean(log)) throw new BlockedException("RELEASE BLOCKED - the checks changed tracked files", ["Commit or revert the changed files, then run build.cmd again."]);
        if (cfg.Publish == "workflow")
        {
            string wf = cfg.Workflow ?? "release.yml";
            log.Info($"[RELEASE] Starting the GitHub Actions workflow {wf} for {plan.Tag}: it builds, signs, tags and publishes on GitHub.");
            if (Cli.Stream("gh", ["workflow", "run", wf, "--ref", plan.Branch, "-f", "version=" + plan.Version], log) != 0)
                throw new BlockedException("RELEASE BLOCKED - the release workflow could not be started", [$"`gh workflow run {wf}` failed (see above). Nothing was published.", "Fix: check that gh is signed in with access to this repository, then run build.cmd again."]);
            string repoName = Cli.Capture("gh", "repo", "view", "--json", "nameWithOwner", "--jq", ".nameWithOwner").Out;
            log.Section($"SUCCESS: GitHub Actions is now building and publishing {plan.Tag}.");
            log.Info($"Watch it: https://github.com/{repoName}/actions/workflows/{wf}");
            return 0;
        }
        try
        {
            Release.CommitVersion(plan, ctx, log);
            if (cfg.NotesFile is { } notesFile && File.Exists(Path.Combine(ctx.Root, notesFile)))
                plan = plan with { Notes = File.ReadAllText(Path.Combine(ctx.Root, notesFile)).Trim() };
            BuildAll(ctx, log);
            if (!Release.TreeClean(log)) throw new StepFailed("The build changed tracked files (listed above).");
        }
        catch
        {
            Release.Undo(plan, cfg, log);
            throw;
        }
        if (!Release.Push(plan, log))
        {
            Release.Undo(plan, cfg, log);
            log.Warn("BUILD OK - but nothing was published: the release commit and tag could not be pushed.");
            return 2;
        }
        if (cfg.Publish == "ci")
        {
            string repo = Cli.Capture("gh", "repo", "view", "--json", "nameWithOwner", "--jq", ".nameWithOwner").Out;
            log.Section($"SUCCESS: {plan.Tag} is pushed. GitHub Actions now builds, signs and publishes it.");
            log.Info($"Watch it: https://github.com/{repo}/actions");
            return 0;
        }
        if (!(cfg.Publish == "script" ? Release.PublishWithScript(plan, ctx, log) : Release.Publish(plan, ctx, log)))
        {
            log.Warn($"BUILD OK - but the release was NOT published. The commit and tag {plan.Tag} are on GitHub; run build.cmd again to finish THIS release.");
            return 2;
        }
        log.Section($"SUCCESS: release {plan.Tag} is live and verified.");
        return 0;
    }

    private static string ReleasedNotes(Context ctx, string tag)
    {
        string? path = ctx.Config.Changelog;
        if (path is null) return string.Empty;
        string full = Path.Combine(ctx.Root, path);
        if (!File.Exists(full)) return string.Empty;
        Match m = Regex.Match(File.ReadAllText(full).Replace("\r\n", "\n", StringComparison.Ordinal), $@"(?ms)^##\s+{Regex.Escape(tag)}\b[^\n]*\n(.*?)(?=^##\s|\z)");
        return m.Success ? m.Groups[1].Value.Trim() : string.Empty;
    }
}
