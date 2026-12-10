using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using Microsoft.Win32;
using System.Linq;
using System.Net.Http;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class ChrisTitusIntegrationService
{
    // The upstream installers can alter a user-owned config file. Snapshot it
    // in memory before invoking PowerShell, restore on failure, clear bytes at end.
    private sealed class UserFileSnapshot : IDisposable
    {
        private readonly string _path;
        private readonly byte[]? _before;
        private bool _committed;
        public UserFileSnapshot(string path)
        {
            _path = path;
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                if (info.Length > 8L * 1024 * 1024)
                    throw new InvalidDataException("Refusing to snapshot a configuration file over 8 MiB.");
                _before = File.ReadAllBytes(path);
            }
        }
        public void Commit() => _committed = true;
        public void Dispose()
        {
            try
            {
                if (_committed) return;
                if (_before == null)
                {
                    if (File.Exists(_path)) File.Delete(_path);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                    AtomicFileService.WriteAllBytesAtomic(_path, _before);
                }
                LogService.Info("integrations", "User configuration rollback completed");
            }
            finally
            {
                if (_before != null)
                    System.Security.Cryptography.CryptographicOperations.ZeroMemory(_before);
            }
        }
    }

    // Owns the previous checkout until its replacement has completed installation
    // and read-back. Dispose rolls back failed/cancelled installers automatically.
    private sealed class StagedRepository(string rootPath, string? previousPath) : IDisposable
    {
        public string RootPath { get; } = rootPath;
        private bool _committed;
        public void Commit()
        {
            _committed = true;
            if (previousPath != null && Directory.Exists(previousPath))
            {
                try { Directory.Delete(previousPath, recursive: true); }
                catch (Exception ex) { LogService.Info("integrations", "Old repo backup retained: " + ex.Message); }
            }
        }

        public void Dispose()
        {
            if (_committed) return;
            try
            {
                if (Directory.Exists(RootPath)) Directory.Delete(RootPath, recursive: true);
                if (previousPath != null && Directory.Exists(previousPath))
                    Directory.Move(previousPath, RootPath);
                LogService.Info("integrations", "Integration repository rollback completed");
            }
            catch (Exception ex)
            {
                // Keep .previous-* on disk for manual recovery if files are locked.
                LogService.Error("integrations", "Integration repository rollback failed; backup retained at " +
                    (previousPath ?? "(none)"), ex);
                throw;
            }
        }
    }

    // Disk-only smoke; never opens the user's PowerShell/Codex configuration.
    internal static void RunStagingTransactionSmoke()
    {
        string temp = Path.Combine(Path.GetTempPath(), "SpankyRepoTx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string root = Path.Combine(temp, "repo");
            string old = root + ".previous-test";
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "original.txt"), "old");
            Directory.Move(root, old);
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "replacement.txt"), "new");
            using (new StagedRepository(root, old)) { /* simulate installer failure */ }
            if (!File.Exists(Path.Combine(root, "original.txt")) ||
                File.Exists(Path.Combine(root, "replacement.txt")) || Directory.Exists(old))
                throw new InvalidOperationException("Failed integration staging did not roll back.");
            Directory.Move(root, old);
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "replacement.txt"), "new");
            using (var transaction = new StagedRepository(root, old))
                transaction.Commit();
            if (!File.Exists(Path.Combine(root, "replacement.txt")) || Directory.Exists(old))
                throw new InvalidOperationException("Successful integration staging did not commit.");

            // Verify profile/config snapshots on failure, success and new file.
            string config = Path.Combine(temp, "config.toml");
            File.WriteAllText(config, "existing=1");
            using (new UserFileSnapshot(config))
                File.WriteAllText(config, "broken=2");
            if (File.ReadAllText(config) != "existing=1")
                throw new InvalidOperationException("Config rollback failed.");
            using (var snapshot = new UserFileSnapshot(config))
            {
                File.WriteAllText(config, "updated=3");
                snapshot.Commit();
            }
            if (File.ReadAllText(config) != "updated=3")
                throw new InvalidOperationException("Committed config was reverted.");
            string newConfig = Path.Combine(temp, "created.toml");
            using (new UserFileSnapshot(newConfig))
                File.WriteAllText(newConfig, "temporary=1");
            if (File.Exists(newConfig))
                throw new InvalidOperationException("Failed new config was not removed.");

        }
        finally { Directory.Delete(temp, recursive: true); }
    }


}
