using System.Text.Json;
using System.Text.RegularExpressions;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace RepoBuild;

internal static class LeakScan
{
    private static readonly string[] SensitiveNames = ["*.pfx", "*.p12", "*.snk", "*.key.pem", "*.password.txt", "*.kdbx", "*.jks", "*.keystore", "*.dmp", "*.mdmp", ".env", "*.env", "id_rsa*", "id_ed25519*", "credentials*.json", "*.ppk"];

    public static string? FindScanner(string root)
    {
        string[] candidates =
        [
            Environment.GetEnvironmentVariable("SANITIZE_EXE") ?? string.Empty,
            Path.Combine(root, "developer_tools", "Sanitize", "ai-sanitize.exe"),
            Path.Combine(root, "Compiled", "ai-sanitize.exe"),
            Path.GetFullPath(Path.Combine(root, "..", "Sanitization", "Compiled", "ai-sanitize.exe")),
        ];
        return candidates.FirstOrDefault(c => c.Length > 0 && File.Exists(c));
    }

    [SupportedOSPlatform("windows")]
    internal static string? OpenToEveryone(string exe)
    {
        const FileSystemRights change = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.Delete
            | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership | (FileSystemRights)0x50000000;
        string[] broad = ["S-1-1-0", "S-1-5-7", "S-1-5-11", "S-1-5-32-545", "S-1-5-32-546"];
        string? folder = Path.GetDirectoryName(Path.GetFullPath(exe));
        string? parent = Path.GetDirectoryName(folder);
        FileSystemSecurity[] rules = [new FileInfo(exe).GetAccessControl(), new DirectoryInfo(folder!).GetAccessControl()];
        if (parent is not null && Path.GetDirectoryName(parent) is not null) rules = [.. rules, new DirectoryInfo(parent).GetAccessControl()];
        for (int i = 0; i < rules.Length; i++)
            foreach (FileSystemAccessRule rule in rules[i].GetAccessRules(true, true, typeof(SecurityIdentifier)))
                if (rule.AccessControlType == AccessControlType.Allow && broad.Contains(rule.IdentityReference.Value) && (rule.FileSystemRights & change) != 0)
                    return i == 0 ? exe : i == 1 ? folder : parent;
        return null;
    }

    public static void Check(string root, List<string> problems, Log log)
    {
        log.Info("[LEAK SCAN] Scanning files, hidden folders and every commit for secrets and personal data...");
        string? exe = FindScanner(root);
        if (exe is null)
        {
            problems.Add(@"The leak scanner ai-sanitize.exe was not found (SANITIZE_EXE, developer_tools\Sanitize, or Sanitization\Compiled next to the repository). Build Sanitization once with its dev_build.cmd.");
            return;
        }
        if (OperatingSystem.IsWindows() && OpenToEveryone(exe) is { } open)
        {
            problems.Add($"Every account on this PC can change {open}, so the leak scanner was not started. Fix: powershell -ExecutionPolicy Bypass -File build\\Folder-Access.ps1 -Folder \"{Path.GetDirectoryName(Path.GetDirectoryName(exe))}\" -Fix");
            return;
        }
        (int code, string json) = Cli.Capture(exe, "scan", root, "--low", "--json");
        if (code == 2 || json.Length == 0)
        {
            problems.Add("The leak scanner failed to run (ai-sanitize.exe scan). Nothing could be checked.");
            return;
        }
        List<Dictionary<string, string>> allow = LoadAllowlist(Path.Combine(root, "build", "sanitize-allowlist.txt"));
        int leaks = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            foreach (JsonElement project in doc.RootElement.GetProperty("projects").EnumerateArray())
            {
                if (!project.TryGetProperty("findings", out JsonElement findings)) continue;
                foreach (JsonElement f in findings.EnumerateArray())
                {
                    var finding = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["severity"] = Text(f, "severity"), ["category"] = Text(f, "category"), ["value"] = Text(f, "value"),
                        ["path"] = Text(f, "path"), ["state"] = Text(f, "state"),
                    };
                    if (finding["path"].Length > 0) seen.Add(finding["path"].Replace('\\', '/'));
                    if (finding["severity"].Equals("low", StringComparison.OrdinalIgnoreCase)) continue;
                    if (finding["state"] == "gitignored-never-committed") continue;
                    if (Allowed(finding, allow)) continue;
                    leaks++;
                    log.Error($"  LEAK {finding["category"]} | {(finding["path"].Length > 0 ? finding["path"] : Text(f, "where"))} | {finding["state"]}");
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            problems.Add("The leak scanner's report could not be read: " + ex.Message);
            return;
        }
        (int lsCode, string tracked) = Cli.Git("ls-files");
        if (lsCode == 0)
            foreach (string rel in tracked.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (IsSensitive(Path.GetFileName(rel)) && seen.Add(rel)) { leaks++; log.Error($"  LEAK Sensitive file | {rel} | tracked"); }
        (int histCode, string added) = Cli.Git("log", "--all", "--diff-filter=A", "--name-only", "--format=");
        if (histCode == 0)
            foreach (string rel in added.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct())
                if (IsSensitive(Path.GetFileName(rel)) && seen.Add(rel)) { leaks++; log.Error($"  LEAK Sensitive file in git history | {rel} | history-only"); }
        if (leaks > 0)
            problems.Add($"The leak scan found {leaks} secret(s) or personal data that would be published (red LEAK lines above). Fix: run Sanitization (sanitize.exe, or ai-sanitize fix <repo> --all), or accept a false alarm in build\\sanitize-allowlist.txt.");
        else
            log.Success("[LEAK SCAN] Nothing sensitive can reach GitHub.");
    }

    private static string Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) ? v.ValueKind switch { JsonValueKind.String => v.GetString() ?? string.Empty, JsonValueKind.Array => string.Join(",", v.EnumerateArray().Select(x => x.ToString())), _ => v.ToString() } : string.Empty;

    private static bool IsSensitive(string name) => SensitiveNames.Any(p => Like(name, p));

    private static bool Like(string value, string pattern) =>
        Regex.IsMatch(value, "^" + Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal) + "$", RegexOptions.IgnoreCase);

    private static List<Dictionary<string, string>> LoadAllowlist(string path)
    {
        var rules = new List<Dictionary<string, string>>();
        if (!File.Exists(path)) return rules;
        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var rule = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in line.Split(';'))
            {
                string[] pair = part.Split('=', 2);
                if (pair.Length == 2) rule[pair[0].Trim()] = pair[1].Trim();
            }
            if (rule.Count > 0) rules.Add(rule);
        }
        return rules;
    }

    private static bool Allowed(Dictionary<string, string> finding, List<Dictionary<string, string>> rules) =>
        rules.Any(rule => rule.All(kv => finding.TryGetValue(kv.Key, out string? actual) && Like(actual.Replace('\\', '/'), kv.Value)));
}
