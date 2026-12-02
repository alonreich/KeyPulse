using System.ComponentModel;
using System.Diagnostics;

namespace RepoBuild;

internal static class Cli
{
    public static string Root { get; set; } = Environment.CurrentDirectory;

    public static int Stream(string file, IEnumerable<string> args, Log log, string? dir = null, IDictionary<string, string>? env = null, Action<string>? onLine = null)
    {
        try
        {
            using Process p = Create(file, args, dir, env);
            p.OutputDataReceived += (_, e) => { if (e.Data is not null) { log.Info(e.Data); onLine?.Invoke(e.Data); } };
            p.ErrorDataReceived += (_, e) => { if (e.Data is not null) { log.Info(e.Data); onLine?.Invoke(e.Data); } };
            p.Start();
            try { p.StandardInput.Close(); } catch (IOException) { }
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            p.WaitForExit();
            return p.ExitCode;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            log.Error($"Could not start '{file}': {ex.Message}");
            return -1;
        }
    }

    public static (int Exit, string Out) Capture(string file, params string[] args) => CaptureIn(null, file, args);

    public static (int Exit, string Out) CaptureIn(string? dir, string file, params string[] args) => CaptureCore(Create(file, args, dir, null));

    /// <summary>
    /// Runs a cmd.exe command line verbatim. ArgumentList escapes embedded quotes as \", which cmd.exe
    /// does not understand, so a quoted path (e.g. "C:\Program Files (x86)\...\VsDevCmd.bat") broke.
    /// /s strips only the outer quote pair, so the inner command keeps its own quoting.
    /// </summary>
    public static (int Exit, string Out) CaptureCmd(string commandLine)
    {
        Process p = Create("cmd.exe", [], null, null);
        p.StartInfo.Arguments = "/d /s /c \"" + commandLine + "\"";
        return CaptureCore(p);
    }

    private static (int Exit, string Out) CaptureCore(Process process)
    {
        try
        {
            using Process p = process;
            p.Start();
            try { p.StandardInput.Close(); } catch (IOException) { }
            Task<string> err = p.StandardError.ReadToEndAsync();
            string output = p.StandardOutput.ReadToEnd();
            _ = err.Result;
            p.WaitForExit();
            return (p.ExitCode, output.Trim());
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return (-1, string.Empty);
        }
    }

    public static (int Exit, string Out) Git(params string[] args) => CaptureIn(Root, "git", args);

    private static Process Create(string file, IEnumerable<string> args, string? dir, IDictionary<string, string>? env)
    {
        ProcessStartInfo info = new()
        {
            FileName = file,
            WorkingDirectory = dir ?? Root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
        info.EnvironmentVariables["GH_PROMPT_DISABLED"] = "1";
        info.EnvironmentVariables["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        info.EnvironmentVariables["DOTNET_NOLOGO"] = "1";
        if (env is not null) foreach ((string k, string v) in env) info.EnvironmentVariables[k] = v;
        foreach (string a in args) info.ArgumentList.Add(a);
        return new Process { StartInfo = info };
    }

    public static string? FindOnPath(string file)
    {
        foreach (string raw in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            string dir = raw.Trim().Trim('"');
            if (dir.Length == 0) continue;
            try
            {
                string candidate = Path.Combine(dir, file);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }

    public static bool EnsureMsvcToolchain(Log log)
    {
        string installer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer");
        if (Directory.Exists(installer) && FindOnPath("vswhere.exe") is null)
            Environment.SetEnvironmentVariable("PATH", installer + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"));
        if (FindOnPath("link.exe") is not null) return true;
        string vswhere = Path.Combine(installer, "vswhere.exe");
        if (!File.Exists(vswhere)) return false;
        (int code, string where) = Capture(vswhere, "-latest", "-products", "*", "-requires", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-property", "installationPath");
        if (code != 0 || where.Length == 0) return false;
        string devCmd = Path.Combine(where.Split('\n')[0].Trim(), "Common7", "Tools", "VsDevCmd.bat");
        if (!File.Exists(devCmd)) return false;
        (int exit, string vars) = CaptureCmd($"\"{devCmd}\" -arch=x64 -host_arch=x64 >nul 2>&1 && set");
        if (exit != 0) return false;
        foreach (string line in vars.Split('\n'))
        {
            int eq = line.IndexOf('=');
            if (eq > 0) Environment.SetEnvironmentVariable(line[..eq], line[(eq + 1)..].TrimEnd('\r'));
        }
        log.Info("[Toolchain] Visual Studio C++ build environment loaded for NativeAOT.");
        return FindOnPath("link.exe") is not null;
    }
}
