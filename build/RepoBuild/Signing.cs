using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

namespace RepoBuild;

internal static class Signing
{
    public static readonly string[] TimestampServers =
    [
        "http://timestamp.digicert.com",
        "http://timestamp.sectigo.com",
        "http://timestamp.globalsign.com/tsa/r6advanced1",
    ];

    public static string? FindThumbprint(Config cfg, string root)
    {
        if (Environment.GetEnvironmentVariable("REPOBUILD_SIGN_THUMB") is { Length: 40 } forced) return InStore(forced) ? forced.ToUpperInvariant() : null;
        foreach (string rel in cfg.ThumbprintFiles)
        {
            string path = Path.Combine(root, rel);
            if (!File.Exists(path)) continue;
            foreach (Match m in Regex.Matches(File.ReadAllText(path), @"(?<![0-9A-Fa-f])[0-9A-Fa-f]{40}(?![0-9A-Fa-f])"))
                if (InStore(m.Value)) return m.Value.ToUpperInvariant();
        }
        return null;
    }

    private static bool InStore(string thumb)
    {
        foreach (StoreLocation location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            try
            {
                using var store = new X509Store(StoreName.My, location);
                store.Open(OpenFlags.ReadOnly);
                X509Certificate2Collection found = store.Certificates.Find(X509FindType.FindByThumbprint, thumb, validOnly: false);
                if (found.Count > 0 && found[0].HasPrivateKey) return true;
            }
            catch (System.Security.Cryptography.CryptographicException) { }
        }
        return false;
    }

    public static void Sign(IReadOnlyList<string> files, Context ctx, Log log)
    {
        if (files.Count == 0) return;
        if (ctx.Thumbprint is null)
        {
            if (!ctx.Dev)
                throw new BlockedException("RELEASE BLOCKED - no signing certificate on this PC", [
                    "An official release is never unsigned. The certificate named in " + string.Join(", ", ctx.Config.ThumbprintFiles) + " must be in Cert:\\CurrentUser\\My with its private key.",
                    "Fix: import the certificate (.pfx) into your Personal certificate store, then run build.cmd again."]);
            log.Warn($"[Sign] Dev build: no signing certificate on this PC, so {files.Count} file(s) stay UNSIGNED. Fine for local testing, never published.");
            return;
        }
        string tsas = string.Join(",", TimestampServers.Select(t => "'" + t + "'"));
        string script =
            "$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue';" +
            "$cert = Get-ChildItem Cert:\\CurrentUser\\My, Cert:\\LocalMachine\\My | Where-Object { $_.Thumbprint -eq $env:RB_THUMB -and $_.HasPrivateKey } | Select-Object -First 1;" +
            "if (-not $cert) { [Console]::WriteLine('[Sign] The signing certificate is not in the store.'); exit 3 };" +
            "$self = $cert.Subject -eq $cert.Issuer;" +
            "foreach ($file in ($env:RB_FILES -split '\\|')) {" +
            " $done = $false;" +
            " $cur = Get-AuthenticodeSignature -LiteralPath $file;" +
            " if ($cur.SignerCertificate -and $cur.SignerCertificate.Thumbprint -eq $cert.Thumbprint -and $cur.TimeStamperCertificate -and ($cur.Status -eq 'Valid' -or ($self -and $cur.Status -eq 'UnknownError'))) { [Console]::WriteLine('[Sign] Already signed and timestamped by this certificate: ' + [IO.Path]::GetFileName($file)); continue };" +
            " foreach ($tsa in @(" + tsas + ")) {" +
            "  try { $sig = Set-AuthenticodeSignature -LiteralPath $file -Certificate $cert -HashAlgorithm SHA256 -TimestampServer $tsa -ErrorAction Stop } catch { [Console]::WriteLine('[Sign] Timestamp server ' + $tsa + ' failed: ' + $_.Exception.Message); continue };" +
            "  $ours = $sig.SignerCertificate -and $sig.SignerCertificate.Thumbprint -eq $cert.Thumbprint;" +
            "  $ok = $ours -and ($sig.Status -eq 'Valid' -or ($self -and $sig.Status -eq 'UnknownError'));" +
            "  if ($ok -and $sig.TimeStamperCertificate) { [Console]::WriteLine('[Sign] Signed and timestamped (' + $tsa + '): ' + [IO.Path]::GetFileName($file)); $done = $true; break };" +
            "  [Console]::WriteLine('[Sign] Timestamp server ' + $tsa + ' gave ' + $sig.Status + ': ' + $sig.StatusMessage) };" +
            " if (-not $done) { [Console]::WriteLine('[Sign] FAILED: ' + $file + ' - no timestamp server worked, and nothing is signed without one.'); exit 1 } };" +
            "exit 0";
        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var env = new Dictionary<string, string>
        {
            ["RB_THUMB"] = ctx.Thumbprint,
            ["RB_FILES"] = string.Join("|", files.Select(Path.GetFullPath)),
            ["PSModulePath"] = Environment.ExpandEnvironmentVariables(@"%ProgramFiles%\WindowsPowerShell\Modules;%SystemRoot%\system32\WindowsPowerShell\v1.0\Modules"),
        };
        string ps = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        int exit = Cli.Stream(File.Exists(ps) ? ps : "powershell", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand", encoded], log, env: env);
        if (exit != 0)
            throw new BlockedException(ctx.Dev ? "DEV BUILD BLOCKED - signing failed" : "RELEASE BLOCKED - signing failed", [
                "Authenticode signing with timestamp failed (see the [Sign] lines above).",
                "Fix: check the internet connection (timestamp servers) and that the certificate is valid, then run again."]);
    }
}
