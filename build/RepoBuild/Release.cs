using System.Security.Cryptography;
using System.Text.Json;

namespace RepoBuild;

internal sealed record Plan(string Version, string Tag, string Branch, string BaseSha, string Notes);

internal static class Release
{
    public static string DefaultBranch()
    {
        (int code, string head) = Cli.Git("symbolic-ref", "--short", "refs/remotes/origin/HEAD");
        return code == 0 && head.Length > 0 ? head.Replace("origin/", string.Empty, StringComparison.Ordinal) : "main";
    }

    public static bool GhReady() => Cli.FindOnPath("gh.exe") is not null && Cli.Capture("gh", "auth", "status").Exit == 0;

    public static Plan Preflight(Context ctx, Log log)
    {
        Config cfg = ctx.Config;
        var problems = new List<string>();
        log.Info("[RELEASE] Checking that this release can be published exactly...");
        if (Cli.FindOnPath("git.exe") is null) throw new BlockedException("RELEASE BLOCKED - git is missing", ["git is not on PATH. Fix: winget install Git.Git"]);
        (int sc, string status) = Cli.Git("status", "--porcelain", "--untracked-files=normal", "--", ".", ":(exclude)developer_tools/test-window.json");
        if (sc != 0) problems.Add("`git status` failed - is this a git checkout?");
        else if (status.Length > 0)
            problems.Add("The working tree has uncommitted or untracked files. Commit (or remove) them first:\n" + string.Join("\n", status.Split('\n').Take(15)));
        (int bc, string branch) = Cli.Git("symbolic-ref", "--short", "HEAD");
        if (bc != 0 || branch.Length == 0) problems.Add("HEAD is detached. Check out the default branch first.");
        string main = DefaultBranch();
        if (branch.Length > 0 && branch != main) problems.Add($"A release is cut from '{main}' only; this is '{branch}'. Fix: git switch {main}");
        string baseSha = string.Empty;
        if (branch.Length > 0)
        {
            if (Cli.Git("fetch", "--quiet", "origin", branch).Exit != 0) problems.Add($"`git fetch origin {branch}` failed, so it cannot be proven that '{branch}' is pushed (no network?).");
            else
            {
                baseSha = Cli.Git("rev-parse", "HEAD").Out;
                (int rc, string remote) = Cli.Git("rev-parse", "origin/" + branch);
                if (rc != 0) problems.Add($"'origin/{branch}' does not exist. Push the branch first.");
                else if (!string.Equals(baseSha, remote, StringComparison.OrdinalIgnoreCase)) problems.Add($"'{branch}' is not identical to 'origin/{branch}'. Push (or pull) first, so the release is built from a commit GitHub has.");
            }
        }
        string tag = "v" + ctx.Version;
        if (Cli.Git("rev-parse", "-q", "--verify", "refs/tags/" + tag).Exit == 0 || Cli.Git("ls-remote", "--tags", "origin", "refs/tags/" + tag).Out.Length > 0)
            problems.Add($"The tag {tag} already exists (another release started at the same moment): run again, the next number is used.");
        bool gh = GhReady();
        if (!gh) problems.Add("The GitHub CLI (gh) is missing or not signed in. Fix: winget install GitHub.cli, then gh auth login");
        string notes = cfg.ChangelogLatest is { } latestPrefix
            ? Versioning.LatestText(ctx.Root, cfg.Changelog, latestPrefix) ?? string.Empty
            : Versioning.PendingText(ctx.Root, cfg.Changelog, cfg.ChangelogPending) ?? string.Empty;
        if (cfg.Changelog is not null && cfg.ChangelogLatest is not null && !Versioning.HasContent(notes))
            problems.Add($"{cfg.Changelog} has no release notes under its newest '{cfg.ChangelogLatest}' heading.");
        else if (cfg.Changelog is not null && cfg.ChangelogLatest is null && !Versioning.HasContent(notes))
            problems.Add($"{cfg.Changelog} has nothing under '## {cfg.ChangelogPending}'. Write the release notes there first.");
        if (cfg.NotesCheck is not null)
        {
            try { Steps.Run([cfg.NotesCheck], ctx, log); }
            catch (StepFailed) { problems.Add("The release notes are not ready (see the [NOTES] lines above). Fix them, then run again."); }
        }
        if (cfg.TechChangelog is not null && Versioning.PendingText(ctx.Root, cfg.TechChangelog, cfg.TechChangelogPending) is null)
            problems.Add($"{cfg.TechChangelog} has no '## {cfg.TechChangelogPending}' section.");
        if (gh && baseSha.Length > 0) RequireGreenCi(baseSha, cfg.RequiredChecks, problems);
        if (cfg.Publish == "local" && (cfg.RequireSigning || cfg.Build.Any(s => s.Raw.TryGetProperty("sign", out _))) && ctx.Thumbprint is null)
            problems.Add("No signing certificate on this PC (" + string.Join(", ", cfg.ThumbprintFiles) + " names it; it must be in Cert:\\CurrentUser\\My with its private key). An official release is never unsigned.");
        LeakScan.Check(ctx.Root, problems, log);
        if (problems.Count > 0) throw new BlockedException("RELEASE BLOCKED - nothing was built, committed, tagged or published", problems);
        return new Plan(ctx.Version, tag, branch, baseSha, notes);
    }

    private static void RequireGreenCi(string sha, List<string> required, List<string> problems) =>
        problems.AddRange(CiProblems(sha, required, at =>
            Cli.Capture("gh", "api", $"repos/{{owner}}/{{repo}}/commits/{at}/check-runs?per_page=100") is (0, string json) ? json : null));

    internal static List<string> CiProblems(string sha, IReadOnlyCollection<string> required, Func<string, string?> checkRuns)
    {
        var problems = new List<string>();
        var open = new List<string>(required);
        string at = sha;
        for (int depth = 0; depth < 100; depth++)
        {
            Dictionary<string, JsonElement> runs;
            try
            {
                if (checkRuns(at) is not { } json) { problems.Add("Could not read the CI results of this commit from GitHub (gh api). A release needs green CI."); return problems; }
                using JsonDocument doc = JsonDocument.Parse(json);
                runs = doc.RootElement.GetProperty("check_runs").EnumerateArray()
                    .GroupBy(r => r.GetProperty("name").GetString() ?? string.Empty)
                    .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.TryGetProperty("started_at", out JsonElement s) ? s.GetString() : string.Empty, StringComparer.Ordinal).First().Clone());
                if (depth == 0 && required.Count == 0 && runs.Count == 0) problems.Add("No CI has run on this commit yet. Push, wait for GitHub Actions to finish, then run again.");
                foreach (string name in depth == 0 ? runs.Keys.Union(open).ToList() : open.ToList())
                {
                    if (!runs.TryGetValue(name, out JsonElement run)) continue;
                    open.Remove(name);
                    string st = run.GetProperty("status").GetString() ?? string.Empty;
                    string concl = run.TryGetProperty("conclusion", out JsonElement c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : string.Empty;
                    if (st != "completed") problems.Add($"CI job '{name}' is still {st}. Rerun in a few minutes.");
                    else if (concl != "success" && (required.Contains(name) || concl is not ("skipped" or "neutral"))) problems.Add($"CI job '{name}' did not pass ({concl}). Fix it first.");
                }
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                problems.Add("The CI results from GitHub could not be read.");
                return problems;
            }
            if (open.Count == 0 || !ChangedOnlyText(at)) break;
            (int code, string parent) = Cli.Git("rev-parse", "--verify", "--quiet", at + "^");
            if (code != 0) break;
            at = parent;
        }
        problems.AddRange(open.Select(name => $"CI job '{name}' has not run on {(at == sha ? "this commit" : "the last code change " + at[..Math.Min(8, at.Length)])}. Wait for it, then run again."));
        return problems;
    }

    internal static bool IsText(string path) =>
        path is "developer_tools/test-window.json" ||
        (path.EndsWith(".md", StringComparison.Ordinal) && (!path.Contains('/') || path.StartsWith("docs/", StringComparison.Ordinal)));

    private static bool ChangedOnlyText(string sha)
    {
        (int code, string names) = Cli.Git("diff", "--name-only", "--no-renames", sha + "^", sha);
        return code == 0 && names.Length > 0 && names.Split('\n').All(n => IsText(n.Trim()));
    }

    public static void CommitVersion(Plan plan, Context ctx, Log log)
    {
        Config cfg = ctx.Config;
        Versioning.Stamp(cfg, ctx, log);
        if (cfg.ChangelogPromote && cfg.ChangelogLatest is null) Versioning.Promote(ctx.Root, cfg.Changelog, cfg.ChangelogPending, plan.Version, cfg.ChangelogFormat);
        Versioning.Promote(ctx.Root, cfg.TechChangelog, cfg.TechChangelogPending, plan.Version, cfg.TechChangelogFormat);
        if (cfg.NotesPromote is not null) Steps.Run([cfg.NotesPromote], ctx, log);
        if (Cli.Git(["add", "--", .. StampedFiles(cfg)]).Exit != 0) throw new StepFailed("The release files could not be staged.");
        bool changed = Cli.Git("diff", "--cached", "--quiet").Exit != 0;
        if ((changed && Cli.Git("commit", "-q", "-m", "release: " + plan.Tag).Exit != 0) || Cli.Git("tag", "-a", plan.Tag, "-m", $"{cfg.Name} {plan.Tag}").Exit != 0)
            throw new StepFailed("The release commit or tag could not be created.");
        log.Info($"[RELEASE] Committed the version stamp and tagged {plan.Tag} (local only until the build succeeds).");
    }

    private static List<string> StampedFiles(Config cfg)
    {
        List<string> files = [.. cfg.VersionFiles.Select(f => f.Path)];
        if (cfg.Changelog is not null) files.Add(cfg.Changelog);
        if (cfg.TechChangelog is not null) files.Add(cfg.TechChangelog);
        files.AddRange(cfg.ReleaseFiles);
        return files;
    }

    public static void Undo(Plan plan, Config cfg, Log log)
    {
        Cli.Git("tag", "-d", plan.Tag);
        bool committed = Cli.Git("rev-parse", "HEAD").Out != plan.BaseSha;
        bool ours = Cli.Git("rev-parse", "HEAD^").Out == plan.BaseSha && Cli.Git("log", "-1", "--format=%s").Out == "release: " + plan.Tag;
        bool undone = committed
            ? ours && Cli.Git("reset", "--keep", "--quiet", plan.BaseSha).Exit == 0
            : Cli.Git(["restore", "--staged", "--worktree", "--source=" + plan.BaseSha, "--", .. StampedFiles(cfg)]).Exit == 0;
        if (undone)
            log.Warn($"[RELEASE] Undone: back at the starting commit, tag {plan.Tag} removed. Nothing was published.");
        else
            log.Warn("[RELEASE] Could not return to the starting commit without losing newer work, so the files were left as they are. The release commit is still on this PC only: check `git status` and `git log`.");
    }

    public static bool TreeClean(Log log)
    {
        (int code, string status) = Cli.Git("status", "--porcelain", "--untracked-files=normal", "--", ".", ":(exclude)developer_tools/test-window.json");
        if (code == 0 && status.Length == 0) return true;
        log.Error("ERROR: the build changed files that git tracks, so the binary would not match the tagged source:");
        foreach (string line in status.Split('\n').Take(15)) log.Error("    " + line);
        return false;
    }

    public static bool Push(Plan plan, Log log)
    {
        int exit = Cli.Stream("git", ["push", "--atomic", "origin", "HEAD:" + plan.Branch, "refs/tags/" + plan.Tag], log);
        if (exit == 0) return true;
        if (Cli.Git("ls-remote", "origin", $"refs/tags/{plan.Tag}^{{}}").Out.StartsWith(Cli.Git("rev-parse", "HEAD").Out + "\t", StringComparison.Ordinal))
        {
            log.Warn("[RELEASE] The push reported an error, but GitHub has the release commit and tag. Continuing.");
            return true;
        }
        log.Error("ERROR: [RELEASE] The release commit and tag could not be pushed (someone pushed meanwhile, or no network).");
        return false;
    }

    public static string? UnfinishedTag(Log log)
    {
        (int code, string tag) = Cli.Git("describe", "--tags", "--exact-match", "HEAD");
        if (code != 0 || !tag.StartsWith('v')) return null;
        if (Cli.Git("ls-remote", "--tags", "origin", "refs/tags/" + tag).Out.Length == 0) return null;
        if (!GhReady()) return null;
        (int vc, string view) = Cli.Capture("gh", "release", "view", tag, "--json", "isDraft");
        if (vc == 0 && !view.Contains("\"isDraft\":true", StringComparison.Ordinal)) return null;
        log.Info($"[RELEASE] HEAD is the pushed release commit of {tag}, but that release is not published: finishing it first.");
        return tag;
    }

    public static bool PublishWithScript(Plan plan, Context ctx, Log log)
    {
        List<string> cmd = ctx.Config.PublishScript;
        if (cmd.Count == 0) { log.Error("ERROR: [PUBLISH] release.publish is \"script\" but release.script is empty in build/app.json."); return false; }
        string sha = Cli.Git("rev-parse", "HEAD").Out.Trim();
        List<string> args = cmd.Skip(1).Select(a => a.Replace("{version}", plan.Version, StringComparison.Ordinal)
            .Replace("{tag}", plan.Tag, StringComparison.Ordinal).Replace("{sha}", sha, StringComparison.Ordinal)).ToList();
        log.Info($"[PUBLISH] Publishing {plan.Tag} from this PC ({Path.GetFileName(args.FirstOrDefault(a => a.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)) ?? cmd[0])})...");
        if (Cli.Stream(cmd[0], args, log, ctx.Root) != 0) { log.Error("ERROR: [PUBLISH] The publish script failed (see above)."); return false; }
        Prune(ctx.Config.Keep, log);
        return true;
    }

    public static bool Publish(Plan plan, Context ctx, Log log)
    {
        Config cfg = ctx.Config;
        List<string> assets = cfg.Assets.SelectMany(a => Steps.Glob(Versioning.Expand(a, ctx), ctx.Root)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (assets.Count == 0) { log.Error("ERROR: [PUBLISH] There is nothing to upload (the release assets are missing)."); return false; }
        var hashes = assets.ToDictionary(a => Path.GetFileName(a), a => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(a))).ToLowerInvariant());
        string notesFile = Path.Combine(ctx.Root, "obj", "release-notes.md");
        Directory.CreateDirectory(Path.GetDirectoryName(notesFile)!);
        File.WriteAllText(notesFile, (plan.Notes.Length > 0 ? plan.Notes : "Improvements and fixes.") + "\n\n### SHA-256\n" + string.Join("\n", hashes.Select(h => $"- {h.Key}: `{h.Value}`")) + "\n");
        (int vc, string view) = Cli.Capture("gh", "release", "view", plan.Tag, "--json", "isDraft");
        if (vc == 0 && view.Contains("\"isDraft\":true", StringComparison.Ordinal))
        {
            log.Info($"[PUBLISH] Removing the earlier unfinished draft of {plan.Tag} (the tag stays)...");
            Cli.Capture("gh", "release", "delete", plan.Tag, "--yes");
        }
        var create = new List<string> { "release", "create", plan.Tag };
        create.AddRange(assets);
        create.AddRange(["--draft", "--verify-tag", "--title", $"{cfg.Name} {plan.Tag}", "--notes-file", notesFile]);
        if (Cli.Stream("gh", create, log) != 0) { log.Error("ERROR: [PUBLISH] The draft release could not be created."); return false; }
        (int ac, string json) = Cli.Capture("gh", "release", "view", plan.Tag, "--json", "assets");
        if (ac != 0) { log.Error("ERROR: [PUBLISH] The uploaded draft could not be read back."); return false; }
        using (JsonDocument doc = JsonDocument.Parse(json))
        {
            foreach ((string name, string hash) in hashes)
            {
                JsonElement? asset = doc.RootElement.GetProperty("assets").EnumerateArray().Cast<JsonElement?>().FirstOrDefault(a => a!.Value.GetProperty("name").GetString() == name);
                string digest = asset is { } a && a.TryGetProperty("digest", out JsonElement d) && d.ValueKind == JsonValueKind.String ? d.GetString()! : string.Empty;
                if (asset is null || (digest.Length > 0 && !string.Equals(digest, "sha256:" + hash, StringComparison.OrdinalIgnoreCase)))
                {
                    log.Error($"ERROR: [PUBLISH] {name} on GitHub does not match the local file. The draft stays unpublished; run build.cmd again.");
                    return false;
                }
            }
        }
        log.Success("[PUBLISH] Every uploaded file matches its SHA-256.");
        if (Cli.Stream("gh", ["release", "edit", plan.Tag, "--draft=false", "--latest"], log) != 0) { log.Error("ERROR: [PUBLISH] The verified draft could not be published."); return false; }
        Prune(cfg.Keep, log);
        return true;
    }

    private static void Prune(int keep, Log log)
    {
        (int code, string json) = Cli.Capture("gh", "release", "list", "--limit", "500", "--json", "tagName,isDraft,publishedAt");
        if (code != 0) { log.Warn("[RETENTION] Could not list releases; nothing pruned."); return; }
        using JsonDocument doc = JsonDocument.Parse(json);
        List<string> published = doc.RootElement.EnumerateArray()
            .Where(r => !r.GetProperty("isDraft").GetBoolean())
            .OrderByDescending(r => r.GetProperty("publishedAt").GetString(), StringComparer.Ordinal)
            .Select(r => r.GetProperty("tagName").GetString()!).ToList();
        var kept = new HashSet<string>(published.Take(keep), StringComparer.Ordinal);
        foreach (string tag in published.Skip(keep))
            if (Cli.Capture("gh", "release", "delete", tag, "--yes", "--cleanup-tag").Exit == 0)
            {
                Cli.Git("tag", "-d", tag);
                log.Info($"[RETENTION] {tag}: old release deleted with its downloads and its tag (the newest {keep} stay).");
            }
            else log.Warn($"[RETENTION] {tag}: the old release could not be deleted.");
        List<string> versionTags = [.. Cli.Git("for-each-ref", "--sort=-creatordate", "--format=%(refname:short)", "refs/tags").Out
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 1 && t[0] == 'v' && char.IsAsciiDigit(t[1]))];
        foreach (string tag in versionTags.Skip(keep).Where(t => !kept.Contains(t)))
        {
            if (Cli.Git("push", "origin", "--delete", "refs/tags/" + tag).Exit != 0 && Cli.Git("ls-remote", "--tags", "origin", "refs/tags/" + tag).Out.Length > 0)
            {
                log.Warn($"[RETENTION] {tag}: the old tag could not be deleted on GitHub.");
                continue;
            }
            Cli.Git("tag", "-d", tag);
            log.Info($"[RETENTION] {tag}: old version tag without a kept release deleted.");
        }
    }
}
