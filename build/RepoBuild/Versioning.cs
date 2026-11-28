using System.Globalization;
using System.Text.RegularExpressions;

namespace RepoBuild;

internal static class Versioning
{
    public static string Release(string scheme, DateTime utc, string? current = null) => scheme switch
    {
        "short" => string.Create(CultureInfo.InvariantCulture, $"{utc.Year % 100}.{utc.Month}.{utc.Day * 100 + utc.Hour}.0"),
        "patch" => Bump(current),
        "day" => string.Create(CultureInfo.InvariantCulture, $"{utc.Year % 100}.{utc.Month}.{utc.Day}"),
        _ => utc.ToString("yyyy.MM.dd.HHmm", CultureInfo.InvariantCulture),
    };

    public static string Dev(string scheme, DateTime utc) => scheme switch
    {
        "short" => string.Create(CultureInfo.InvariantCulture, $"0.{utc.Year % 100}.{(utc.DayOfYear - 1) * 24 + utc.Hour}.{utc.Minute}"),
        "patch" => string.Create(CultureInfo.InvariantCulture, $"0.{utc.Year % 100 * 100 + utc.Month}.{utc.Day * 100 + utc.Hour}"),
        _ => string.Create(CultureInfo.InvariantCulture, $"0.{utc.Year % 100 * 100 + utc.Month}.{utc.Day * 100 + utc.Hour}.{utc.Minute}"),
    };

    private static string Bump(string? current)
    {
        if (current is null || !Version.TryParse(current.Split('-')[0], out Version? v))
            throw new BlockedException("RELEASE BLOCKED - the current version could not be read", ["The first version file in build/app.json must hold a version like 3.1.0."]);
        return string.Create(CultureInfo.InvariantCulture, $"{v.Major}.{Math.Max(0, v.Minor)}.{Math.Max(0, v.Build) + 1}");
    }

    public static string? ReadCurrent(Config cfg, string root)
    {
        VersionFile? f = cfg.VersionFiles.FirstOrDefault();
        if (f is null) return null;
        string path = Path.Combine(root, f.Path);
        if (!File.Exists(path)) return null;
        string text = File.ReadAllText(path);
        if (f.XmlTags.Length > 0)
        {
            Match m = Regex.Match(text, $@"<{Regex.Escape(f.XmlTags[0])}\b[^>]*>([^<]*)</{Regex.Escape(f.XmlTags[0])}>");
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }
        if (f.Regex is { } rx)
        {
            Match m = Regex.Match(text, rx);
            return m.Success && m.Groups.Count > 3 ? m.Groups[3].Value.Trim() : null;
        }
        return text.Trim();
    }

    public static int Code(string version)
    {
        Version v = Version.Parse(version);
        if (v.Major == 0) return Math.Max(1, v.Build * 100 + Math.Max(0, v.Revision));
        int year = v.Major % 100;
        return v.Major >= 1000
            ? year * 1_000_000 + v.Minor * 10_000 + v.Build * 100 + Math.Max(0, v.Revision) / 100
            : year * 1_000_000 + v.Minor * 10_000 + v.Build;
    }

    public static string Three(string version)
    {
        string[] parts = version.Split('.');
        return string.Join('.', parts.Take(3));
    }

    public static string Expand(string text, Context ctx) => text
        .Replace("{repo}", ctx.Root, StringComparison.Ordinal)
        .Replace("{version}", ctx.Version, StringComparison.Ordinal)
        .Replace("{version3}", Three(ctx.Version), StringComparison.Ordinal)
        .Replace("{code}", Code(ctx.Version).ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
        .Replace("{mode}", ctx.Dev ? "dev" : "release", StringComparison.Ordinal)
        .Replace("{outputDir}", ctx.Config.OutputDir, StringComparison.Ordinal);

    public static void Stamp(Config cfg, Context ctx, Log log)
    {
        foreach (VersionFile f in cfg.VersionFiles)
        {
            string path = Path.Combine(ctx.Root, f.Path);
            if (!File.Exists(path)) throw new BlockedException("RELEASE BLOCKED - a version file is missing", [$"{f.Path} is listed in build\\app.json but does not exist."]);
            string text = File.ReadAllText(path);
            string updated = text;
            foreach (string tag in f.XmlTags)
                updated = Regex.Replace(updated, $@"(<{Regex.Escape(tag)}\b[^>]*>)[^<]*(</{Regex.Escape(tag)}>)", m => m.Groups[1].Value + ctx.Version + m.Groups[2].Value);
            if (f.Manifest)
                updated = Regex.Replace(updated, @"(<assemblyIdentity\b[^>]*?\sversion="")[^""]*("")", m => m.Groups[1].Value + ctx.Version + m.Groups[2].Value);
            if (f.Regex is { } rx)
                updated = Regex.Replace(updated, rx, m => m.Groups[1].Value + Expand(f.Format ?? "{version}", ctx) + (m.Groups.Count > 2 ? m.Groups[2].Value : string.Empty));
            if (f.XmlTags.Length == 0 && !f.Manifest && f.Regex is null)
                updated = ctx.Version + (text.EndsWith('\n') ? Environment.NewLine : string.Empty);
            File.WriteAllText(path, updated, new System.Text.UTF8Encoding(text.Length > 0 && File.ReadAllBytes(path).AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })));
            log.Info($"[VERSION] {f.Path} -> {ctx.Version}");
        }
    }

    public static string? PendingText(string root, string? path, string pending)
    {
        if (path is null) return null;
        string full = Path.Combine(root, path);
        if (!File.Exists(full)) return null;
        Match m = Regex.Match(File.ReadAllText(full).Replace("\r\n", "\n", StringComparison.Ordinal), $@"(?ms)^##\s+{Regex.Escape(pending)}\s*\n(.*?)(?=^##\s|\z)");
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    public static string? LatestText(string root, string? path, string prefix)
    {
        if (path is null) return null;
        string full = Path.Combine(root, path);
        if (!File.Exists(full)) return null;
        string text = File.ReadAllText(full).Replace("\r\n", "\n", StringComparison.Ordinal);
        int start = text.IndexOf("\n" + prefix, StringComparison.Ordinal);
        if (start < 0) return null;
        int body = text.IndexOf('\n', start + 1);
        if (body < 0) return null;
        int end = text.IndexOf("\n" + prefix, body, StringComparison.Ordinal);
        string section = end < 0 ? text[(body + 1)..] : text[(body + 1)..end];
        int rule = section.IndexOf("\n---", StringComparison.Ordinal);
        return (rule >= 0 ? section[..rule] : section).Trim();
    }

    public static bool HasContent(string? text) =>
        text is not null && System.Text.RegularExpressions.Regex.Replace(text, "(?s)<!--.*?-->", string.Empty).Split('\n').Select(l => l.Trim()).Any(l => l.Length > 0 && !l.StartsWith('#') && l != "-" && l != "---"
            && !l.Equals("- None.", StringComparison.OrdinalIgnoreCase) && !l.Equals("- None", StringComparison.OrdinalIgnoreCase));

    public static void Promote(string root, string? path, string pending, string version, string format = "## v{version} ({date})")
    {
        if (path is null) return;
        string full = Path.Combine(root, path);
        if (!File.Exists(full)) return;
        string text = File.ReadAllText(full);
        string nl = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var rx = new Regex($@"(?m)^##\s+{Regex.Escape(pending)}\s*$");
        string date = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        text = rx.Replace(text, $"## {pending}{nl}{nl}" + format.Replace("{version}", version, StringComparison.Ordinal).Replace("{date}", date, StringComparison.Ordinal), 1);
        File.WriteAllText(path: full, contents: text, encoding: new System.Text.UTF8Encoding(false));
    }
}
