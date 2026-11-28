using System.Diagnostics;
using System.Text.Json;

namespace RepoBuild;

internal sealed class Context
{
    public required string Root { get; init; }
    public required Config Config { get; init; }
    public required bool Dev { get; init; }
    public required string Version { get; set; }
    public string? Thumbprint { get; set; }
    public bool DevRun { get; init; }
}

internal sealed class StepFailed(string message) : Exception(message);

internal static class Steps
{
    public static void Run(IEnumerable<Step> steps, Context ctx, Log log)
    {
        foreach (Step step in steps)
        {
            bool flaggedForDevRun = step.Raw.TryGetProperty("devRun", out JsonElement dr) && dr.ValueKind == JsonValueKind.True;
            if (!step.Applies(ctx.Dev, ctx.DevRun) && !(ctx.DevRun && flaggedForDevRun)) continue;
            JsonElement s = step.Raw;
            if (Config.Str(s, "title") is { } title) log.Info("[STEP] " + Versioning.Expand(title, ctx));
            if (s.TryGetProperty("aot", out JsonElement aot) && aot.GetBoolean() && !Cli.EnsureMsvcToolchain(log))
                throw new BlockedException((ctx.Dev ? "DEV BUILD" : "RELEASE") + " BLOCKED - the NativeAOT C++ linker is missing",
                    ["NativeAOT needs link.exe from Visual Studio (or Build Tools) with \"Desktop development with C++\".", "Fix: winget install Microsoft.VisualStudio.2022.BuildTools, add the C++ workload, then run again."]);
            if (s.TryGetProperty("run", out JsonElement run)) RunCommand(s, run, ctx, log);
            if (s.TryGetProperty("sign", out JsonElement sign)) Signing.Sign(Glob(sign, ctx), ctx, log);
            if (s.TryGetProperty("copy", out JsonElement copy)) Copy(copy, ctx, log);
            if (s.TryGetProperty("move", out JsonElement move)) Move(move, ctx);
            if (s.TryGetProperty("delete", out JsonElement del))
                foreach (JsonElement p in del.EnumerateArray())
                {
                    string target = Versioning.Expand(p.GetString()!, ctx);
                    if (target.Contains('*') || target.Contains('?')) foreach (string f in Glob(target, ctx.Root)) Delete(f);
                    else Delete(Inside(ctx.Root, target));
                }
            if (s.TryGetProperty("zip", out JsonElement zip))
            {
                string from = Inside(ctx.Root, Versioning.Expand(Config.Str(zip, "from")!, ctx));
                string to = Inside(ctx.Root, Versioning.Expand(Config.Str(zip, "to")!, ctx));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                if (File.Exists(to)) File.Delete(to);
                System.IO.Compression.ZipFile.CreateFromDirectory(from, to, System.IO.Compression.CompressionLevel.Optimal, includeBaseDirectory: false);
            }
            if (s.TryGetProperty("sha256", out JsonElement sha))
                foreach (string file in Glob(sha, ctx))
                {
                    string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)));
                    File.WriteAllText(file + ".sha256", $"{hash}  {Path.GetFileName(file)}{Environment.NewLine}");
                    log.Info($"[SHA-256] {Path.GetFileName(file)}: {hash}");
                }
            if (s.TryGetProperty("mkdir", out JsonElement mk))
                foreach (JsonElement p in mk.EnumerateArray()) Directory.CreateDirectory(Inside(ctx.Root, Versioning.Expand(p.GetString()!, ctx)));
        }
    }

    private static void RunCommand(JsonElement s, JsonElement run, Context ctx, Log log)
    {
        string[] parts = run.EnumerateArray().Select(a => Environment.ExpandEnvironmentVariables(Versioning.Expand(a.GetString()!, ctx))).ToArray();
        var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (s.TryGetProperty("env", out JsonElement e))
            foreach (JsonProperty p in e.EnumerateObject()) env[p.Name] = Environment.ExpandEnvironmentVariables(Versioning.Expand(p.Value.GetString() ?? string.Empty, ctx));
        string dir = Config.Str(s, "dir") is { } d ? Inside(ctx.Root, Versioning.Expand(d, ctx)) : ctx.Root;
        bool crashed = false;
        int exit = Cli.Stream(parts[0], parts.Skip(1), log, dir, env, line =>
        {
            if (line.Contains("NativeAotFatalErrorException", StringComparison.Ordinal) || line.Contains("CodeGenerationFailedException", StringComparison.Ordinal) || line.Contains("error IL1013", StringComparison.Ordinal)) crashed = true;
        });
        if (exit != 0 && crashed && s.TryGetProperty("aot", out _))
        {
            log.Warn("[NativeAOT] The ILC compiler crashed internally; retrying single-threaded...");
            exit = Cli.Stream(parts[0], parts.Skip(1).Append("-p:IlcSingleThreaded=true"), log, dir, env);
        }
        if (exit != 0) throw new StepFailed($"{(Config.Str(s, "title") is { } t ? Versioning.Expand(t, ctx) : null) ?? string.Join(' ', parts.Take(3))} failed (exit {exit}). Scroll up for the first error.");
    }

    public static string Inside(string root, string rel)
    {
        string full = Path.GetFullPath(Path.Combine(root, rel));
        string boundary = Path.GetFullPath(root).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        if (!full.StartsWith(boundary, StringComparison.OrdinalIgnoreCase) && !string.Equals(full.TrimEnd('\\'), boundary.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            throw new StepFailed($"Refusing a path outside the repository: {rel}");
        return full;
    }

    public static List<string> Glob(JsonElement list, Context ctx) =>
        list.EnumerateArray().SelectMany(p => Glob(Versioning.Expand(p.GetString()!, ctx), ctx.Root)).ToList();

    public static IEnumerable<string> Glob(string pattern, string root)
    {
        string full = Inside(root, pattern);
        string dir = Path.GetDirectoryName(full)!;
        string name = Path.GetFileName(full);
        if (!name.Contains('*') && !name.Contains('?')) return File.Exists(full) ? [full] : [];
        return Directory.Exists(dir) ? Directory.GetFiles(dir, name).OrderBy(f => f, StringComparer.OrdinalIgnoreCase) : [];
    }

    private static void Copy(JsonElement copy, Context ctx, Log log)
    {
        string to = Inside(ctx.Root, Versioning.Expand(Config.Str(copy, "to")!, ctx));
        Directory.CreateDirectory(to);
        if (Config.Str(copy, "from") is { } from)
            foreach (string file in Glob(Versioning.Expand(from, ctx), ctx.Root))
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        if (Config.Str(copy, "dirFrom") is { } srcDir)
        {
            string src = Inside(ctx.Root, Versioning.Expand(srcDir, ctx));
            if (Directory.Exists(src)) CopyTree(src, Path.Combine(to, Path.GetFileName(src.TrimEnd('\\'))));
        }
    }

    private static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (string d in Directory.GetDirectories(from)) CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
    }

    private static void Move(JsonElement move, Context ctx)
    {
        string from = Inside(ctx.Root, Versioning.Expand(Config.Str(move, "from")!, ctx));
        string to = Inside(ctx.Root, Versioning.Expand(Config.Str(move, "to")!, ctx));
        if (!File.Exists(from)) throw new StepFailed($"Expected build output is missing: {from}");
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        File.Move(from, to, overwrite: true);
    }

    public static void Delete(string path)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else if (File.Exists(path)) File.Delete(path);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(500);
            }
        }
        if (Directory.Exists(path) || File.Exists(path)) throw new StepFailed($"Could not remove {path} (a program still uses it).");
    }

    public static void CloseRepoProcesses(string root, Log log)
    {
        string prefix = Path.GetFullPath(root).TrimEnd('\\') + "\\";
        int self = Environment.ProcessId;
        var owned = new List<Process>();
        foreach (Process p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == self) { p.Dispose(); continue; }
                string? file = p.MainModule?.FileName;
                if (file is not null && file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !file.StartsWith(prefix + "build\\", StringComparison.OrdinalIgnoreCase)) { owned.Add(p); continue; }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException) { }
            p.Dispose();
        }
        if (owned.Count == 0) return;
        foreach (Process p in owned)
        {
            log.Info($"[CLOSE] Closing {p.ProcessName} (PID {p.Id}), started from this repository...");
            try { p.CloseMainWindow(); } catch (InvalidOperationException) { }
        }
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && owned.Any(p => { try { return !p.HasExited; } catch (InvalidOperationException) { return false; } })) Thread.Sleep(250);
        foreach (Process p in owned)
        {
            try { if (!p.HasExited) { p.Kill(entireProcessTree: true); p.WaitForExit(5000); } } catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            p.Dispose();
        }
    }
}
