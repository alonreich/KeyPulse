using System;
using System.Security.Cryptography;
using System.Text;

namespace KeyPulse
{
    /// <summary>
    /// ISSUE_3: shortcut targets are protected with a key derived from the current Windows account
    /// (DPAPI), not with a key hard-coded into the executable. A copy of config.json taken from this
    /// machine is useless on another account or another PC.
    ///
    /// Two rules that must never be relaxed:
    ///   1. NEVER return the stored cipher text when decryption fails. The old code did exactly that,
    ///      so a shortcut's target silently became the literal string "ENC:8Kd2..." and the shortcut
    ///      quietly stopped working with no explanation. Failure is reported, never disguised.
    ///   2. Retired "ENC:" entries are never decrypted with an embedded static key; TryUnprotect returns
    ///      false so the caller flags TargetUnreadable cleanly instead of exposing a hardcoded key.
    /// </summary>
    public static class CryptoHelper
    {
        private const string DpapiPrefix = "DPAPI:";
        private const string LegacyPrefix = "ENC:";

        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("KeyPulse.Target.v1");

        /// <summary>True when this machine could not protect data at all (broken CAPI, roaming profile).</summary>
        public static bool ProtectionUnavailable { get; private set; }

        /// <summary>
        /// ISSUE_10: raised ONCE, the first time Windows refuses to protect a target, so the UI can
        /// tell the user plainly instead of leaving the only trace in a log file. Static event:
        /// instance handlers MUST detach on close.
        /// </summary>
        public static event Action<string>? ProtectionFailed;
        private static bool _protectionFailureAnnounced;

        /// <summary>Turns a plain target into the string written to config.json.</summary>
        public static string Protect(string plainText)
        {
            if (string.IsNullOrEmpty(plainText)) return plainText ?? string.Empty;

            try
            {
                var protectedBytes = ProtectedData.Protect(
                    Encoding.UTF8.GetBytes(plainText), Entropy, DataProtectionScope.CurrentUser);
                return DpapiPrefix + Convert.ToBase64String(protectedBytes);
            }
            catch (Exception ex)
            {
                ProtectionUnavailable = true;
                Program.LogCrash("Target protection unavailable, storing in readable form: " + ex.Message);

                if (!_protectionFailureAnnounced)
                {
                    _protectionFailureAnnounced = true;
                    try { ProtectionFailed?.Invoke(ex.Message); }
                    catch (Exception notifyEx) { Program.LogDebug("Protection notice failed: " + notifyEx.Message); }
                }

                return plainText;
            }
        }

        /// <summary>
        /// Reads a stored target. Returns false ONLY when the value was encrypted and could not be
        /// decrypted - the caller must then tell the user, not substitute garbage.
        /// </summary>
        public static bool TryUnprotect(string? stored, out string plainText)
        {
            plainText = string.Empty;
            if (string.IsNullOrEmpty(stored)) return true;

            if (stored.StartsWith(DpapiPrefix, StringComparison.Ordinal))
            {
                try
                {
                    var buffer = Convert.FromBase64String(stored.Substring(DpapiPrefix.Length));
                    var plainBytes = ProtectedData.Unprotect(buffer, Entropy, DataProtectionScope.CurrentUser);
                    plainText = Encoding.UTF8.GetString(plainBytes);
                    return true;
                }
                catch (Exception ex)
                {
                    Program.LogDebug("Target could not be decrypted for this Windows account: " + ex.Message);
                    return false;
                }
            }

            if (stored.StartsWith(LegacyPrefix, StringComparison.Ordinal))
            {
                Program.LogDebug("Retired legacy ENC: target encountered; flagging unreadable.");
                return false;
            }

            plainText = stored;
            return true;
        }
    }
}
