using System.Text.Json;

namespace RepoBuild;

internal sealed record Step(JsonElement Raw)
{
    public string When => Raw.TryGetProperty("when", out JsonElement w) ? w.GetString() ?? "always" : "always";
    public static bool Ci { get; set; }
    public bool Applies(bool dev, bool devRun = false) => When switch { "dev" => dev && !devRun, "release" => !dev, "devrun" => devRun, "ci" => Ci, "local" => !Ci && !devRun, _ => !devRun };
}

internal sealed record VersionFile(string Path, string[] XmlTags, bool Manifest, string? Regex, string? Format);

internal sealed record DevRunConfig(string? Project, string? Exe, string Configuration, string[] Args, Dictionary<string, string> Env, string Home, bool Wait, string[] Command);

internal sealed class Config
{
    public required string Name { get; init; }
    public required string Scheme { get; init; }
    public required List<VersionFile> VersionFiles { get; init; }
    public string? Changelog { get; init; }
    public string ChangelogPending { get; init; } = "Unreleased";
    public string? TechChangelog { get; init; }
    public string TechChangelogPending { get; init; } = "Unreleased";
    public string TechChangelogFormat { get; init; } = "## v{version} ({date})";
    public required List<Step> Checks { get; init; }
    public required List<Step> Build { get; init; }
    public required List<string> Clean { get; init; }
    public required List<string> Outputs { get; init; }
    public required string OutputDir { get; init; }
    public required List<string> Assets { get; init; }
    public required List<string> ThumbprintFiles { get; init; }
    public required string Publish { get; init; }
    public int Keep { get; init; } = 10;
    public required List<string> RequiredChecks { get; init; }
    public required List<string> ReleaseFiles { get; init; }
    public DevRunConfig? DevRun { get; init; }
    public required List<string> PrivacyScan { get; init; }
    public Step? NotesCheck { get; init; }
    public Step? NotesPromote { get; init; }
    public string? NotesFile { get; init; }
    public bool RequireSigning { get; init; }
    public bool ChangelogPromote { get; init; } = true;
    public string? Workflow { get; init; }
    public required List<string> PublishScript { get; init; }
    public string? ChangelogLatest { get; init; }
    public string ChangelogFormat { get; init; } = "## v{version} ({date})";

    public static Config Load(string root)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(root, "build", "app.json")),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        JsonElement r = doc.RootElement.Clone();
        JsonElement version = Get(r, "version");
        JsonElement release = Get(r, "release");
        JsonElement sign = Get(r, "sign");
        DevRunConfig? devRun = null;
        if (r.TryGetProperty("devRun", out JsonElement d))
        {
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (d.TryGetProperty("env", out JsonElement e))
                foreach (JsonProperty p in e.EnumerateObject()) env[p.Name] = p.Value.GetString() ?? string.Empty;
            devRun = new DevRunConfig(Str(d, "project"), Str(d, "exe"), Str(d, "configuration") ?? "Debug", Strings(d, "args").ToArray(), env,
                Str(d, "home") ?? "%LOCALAPPDATA%\\" + (Str(r, "name") ?? "App").Replace(" ", string.Empty) + "_DEV", !d.TryGetProperty("wait", out JsonElement wt) || wt.GetBoolean(), Strings(d, "run").ToArray());
        }
        var files = new List<VersionFile>();
        if (version.ValueKind == JsonValueKind.Object && version.TryGetProperty("files", out JsonElement vf))
            foreach (JsonElement f in vf.EnumerateArray())
                files.Add(new VersionFile(Str(f, "path")!, Strings(f, "xml").ToArray(), f.TryGetProperty("manifest", out JsonElement m) && m.GetBoolean(), Str(f, "regex"), Str(f, "format")));
        List<string> outputs = Strings(r, "outputs");
        JsonElement changelog = Get(r, "changelog");
        JsonElement tech = Get(r, "techChangelog");
        return new Config
        {
            Name = Str(r, "name") ?? "App",
            Scheme = Str(version, "scheme") ?? "calver",
            VersionFiles = files,
            Changelog = Str(changelog, "path"),
            ChangelogPending = Str(changelog, "pending") ?? "Unreleased",
            TechChangelog = Str(tech, "path"),
            TechChangelogPending = Str(tech, "pending") ?? "Unreleased",
            TechChangelogFormat = Str(tech, "format") ?? "## v{version} ({date})",
            Checks = Steps(r, "checks"),
            Build = Steps(r, "build"),
            Clean = Strings(r, "clean"),
            Outputs = outputs,
            OutputDir = Str(r, "outputDir") ?? "compiled",
            Assets = r.TryGetProperty("assets", out _) ? Strings(r, "assets") : outputs,
            ThumbprintFiles = Strings(sign, "thumbprintFiles"),
            Publish = Str(release, "publish") ?? "local",
            Keep = release.ValueKind == JsonValueKind.Object && release.TryGetProperty("keep", out JsonElement k) ? k.GetInt32() : 10,
            RequiredChecks = Strings(release, "requiredChecks"),
            ReleaseFiles = Strings(release, "files"),
            DevRun = devRun,
            PrivacyScan = Strings(r, "privacyScan"),
            NotesCheck = Get(r, "notes") is { ValueKind: JsonValueKind.Object } n1 && n1.TryGetProperty("check", out JsonElement nc) ? new Step(nc.Clone()) : null,
            NotesPromote = Get(r, "notes") is { ValueKind: JsonValueKind.Object } n2 && n2.TryGetProperty("promote", out JsonElement np) ? new Step(np.Clone()) : null,
            NotesFile = Str(Get(r, "notes"), "file"),
            ChangelogPromote = !(changelog.ValueKind == JsonValueKind.Object && changelog.TryGetProperty("promote", out JsonElement pr) && !pr.GetBoolean()),
            Workflow = Str(release, "workflow"),
            PublishScript = Strings(release, "script"),
            ChangelogLatest = Str(changelog, "latest"),
            ChangelogFormat = Str(changelog, "format") ?? "## v{version} ({date})",
            RequireSigning = sign.ValueKind == JsonValueKind.Object && sign.TryGetProperty("required", out JsonElement req) && req.GetBoolean(),
        };
    }

    private static JsonElement Get(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) ? v : default;

    public static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static List<string> Strings(JsonElement e, string name)
    {
        var list = new List<string>();
        if (e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Array)
            foreach (JsonElement s in v.EnumerateArray()) if (s.GetString() is { } t) list.Add(t);
        return list;
    }

    private static List<Step> Steps(JsonElement e, string name)
    {
        var list = new List<Step>();
        if (e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Array)
            foreach (JsonElement s in v.EnumerateArray()) list.Add(new Step(s.Clone()));
        return list;
    }
}
