using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public sealed record GoogleDriveAuthStatus(
    bool Configured,
    bool SignedIn,
    string Account,
    string LastError);

public static class GoogleDriveOAuthService
{
    private static readonly string StateDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "SpankyhoOptimizer");
    private static readonly string TokenPath = Path.Combine(StateDir, "google-oauth-token.bin");
    private static readonly object CacheGate = new();
    private static string _lastError = string.Empty;
    private static long _tokenEpoch;

    // Read-only fence for asynchronous cloud operations. SignOut advances this
    // epoch after durable token deletion, invalidating in-flight cloud work.
    internal static long ReadSessionEpoch()
    {
        lock (CacheGate) return _tokenEpoch;
    }

    // Keep durable token mutation under the same lock as logout. A refresh
    // started before logout must never re-create a token after sign-out.
    private static bool TryCommitTokenMutation(long? expectedEpoch, Action commit)
    {
        lock (CacheGate)
        {
            if (expectedEpoch.HasValue && expectedEpoch.Value != _tokenEpoch)
                return false;
            commit();
            return true;
        }
    }

    private static void DeleteTokenAndClearCache(string path, Action clear)
    {
        // A sharing violation/ACL error means sign-out did NOT succeed.
        // Never clear in-memory state while leaving a usable token on disk.
        // File.Exists can hide access errors by returning false, therefore
        // attempt deletion directly and trust only its completion.
        File.Delete(path);
        clear();
    }

    internal static string RunSignOutPersistenceSafetySmoke()
    {
        string root = Path.Combine(Path.GetTempPath(),
            "spanky-google-signout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string path = Path.Combine(root, "synthetic-token.dat");
            File.WriteAllText(path, "fake-token-for-test-only");
            bool cleared = false;
            bool deletionRejected = false;
            using (var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try { DeleteTokenAndClearCache(path, () => cleared = true); }
                catch (IOException) { deletionRejected = true; }
            }
            if (!deletionRejected || cleared || !File.Exists(path))
                throw new InvalidOperationException(
                    "Google sign-out falsely reported success despite a locked token file.");

            DeleteTokenAndClearCache(path, () => cleared = true);
            if (!cleared || File.Exists(path))
                throw new InvalidOperationException("Google sign-out did not delete the token first.");

            long before;
            lock (CacheGate) before = _tokenEpoch;
            bool saved = false;
            if (!TryCommitTokenMutation(before, () => saved = true) || !saved)
                throw new InvalidOperationException("Current Google token generation cannot persist.");
            lock (CacheGate) _tokenEpoch++;
            saved = false;
            if (TryCommitTokenMutation(before, () => saved = true) || saved)
                throw new InvalidOperationException("A late token refresh resurrected a signed-out session.");

            return "GOOGLE_SIGNOUT_PERSISTENCE_SMOKE_OK lockedTokenPreserved=true " +
                "successfulDeletion=true staleRefreshRejected=true liveCredentialsTouched=0";
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    public static string LoadClientId() => string.Empty;

    public static bool SignOut()
    {
        lock (CacheGate)
        {
            try
            {
                DeleteTokenAndClearCache(TokenPath, () => { _tokenEpoch++; });
                _lastError = string.Empty;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _lastError = "Odhlášení Google Drive se nezdařilo; uložený token je stále aktivní.";
                LogService.Error("google-drive", _lastError, ex);
                return false;
            }
        }
    }

    public static GoogleDriveAuthStatus ReadStatus() =>
        new(false, false, string.Empty, _lastError);

    public static Task<bool> SignInAsync(CancellationToken token) =>
        Task.FromResult(false);

    public static Task<string?> GetAccessTokenAsync(CancellationToken token) =>
        Task.FromResult<string?>(null);
}
