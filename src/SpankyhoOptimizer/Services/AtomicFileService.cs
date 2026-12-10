using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class AtomicFileService
{
    // A crashed writer leaves its uniquely named sidecar behind. Only remove
    // clearly stale ones so a live writer in another process is never harmed.
    private static readonly TimeSpan StaleTempAge = TimeSpan.FromMinutes(10);

    private static void RemoveStaleTemps(string path)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
            string pattern = Path.GetFileName(path) + ".tmp.*";
            foreach (string stale in Directory.EnumerateFiles(dir, pattern))
            {
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(stale) > StaleTempAge)
                        File.Delete(stale);
                }
                catch { }
            }
        }
        catch { }
    }

    public static async Task WriteTextAsync(string path, string content, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (RustNativeCore.TryAtomicWriteBytes(path, NoBomUtf8.GetBytes(content)))
            return;

        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        RemoveStaleTemps(path);
        string temp = path + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                await writer.WriteAsync(content.AsMemory(), token).ConfigureAwait(false);
                await writer.FlushAsync(token).ConfigureAwait(false);
#pragma warning disable CA1849 // Intentional durability barrier: Flush(true) commits file contents/metadata to stable storage.
                stream.Flush(true);
#pragma warning restore CA1849
            }
            Replace(temp, path);
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }
    public static void WriteText(string path, string content)
    {
        if (RustNativeCore.TryAtomicWriteBytes(path, NoBomUtf8.GetBytes(content)))
            return;

        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        RemoveStaleTemps(path);
        string temp = path + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            using (var stream = new FileStream(temp, FileMode.Open, FileAccess.Write, FileShare.None)) stream.Flush(true);
            Replace(temp, path);
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }

    // Byte payloads (already-serialized UTF-8 JSON) skip the transient string
    // while keeping the same unique-sidecar, cross-process-safe replacement.
    internal static void WriteAllBytesAtomic(string path, byte[] bytes)
    {
        if (RustNativeCore.TryAtomicWriteBytes(path, bytes))
            return;

        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        RemoveStaleTemps(path);
        string temp = path + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                       65536, FileOptions.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                // Same durability barrier as the text writers: Flush(true) commits bytes before the rename.
                stream.Flush(true);
            }
            Replace(temp, path);
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }

    private static readonly UTF8Encoding NoBomUtf8 = new(false);

    // Callers that keep their own swap rule (create-new vs overwrite, or a
    // read-back/validation between the write and the swap) still need the same
    // pre-swap barrier as the atomic writers: without Flush(true) a power loss
    // can rename a zero-length file over the only copy of the data.
    internal static void WriteDurableTemp(string temp, byte[] bytes)
    {
        if (RustNativeCore.TryAtomicWriteDurableTemp(temp, bytes, out bool alreadyExists))
            return;
        if (alreadyExists)
            throw new IOException($"The file '{temp}' already exists.");

        using var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes, 0, bytes.Length);
        stream.Flush(flushToDisk: true);
    }

    internal static void WriteDurableTemp(string temp, string content)
        => WriteDurableTemp(temp, NoBomUtf8.GetBytes(content));

    internal static async Task WriteDurableTempAsync(string temp, byte[] bytes, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (RustNativeCore.TryAtomicWriteDurableTemp(temp, bytes, out bool alreadyExists))
            return;
        if (alreadyExists)
            throw new IOException($"The file '{temp}' already exists.");

        await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write,
                       FileShare.None, 65536, FileOptions.Asynchronous))
        {
            await stream.WriteAsync(bytes, token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);
#pragma warning disable CA1849 // Intentional durability barrier before the caller's rename.
            stream.Flush(true);
#pragma warning restore CA1849
        }
    }

    internal static Task WriteDurableTempAsync(string temp, string content, CancellationToken token = default)
        => WriteDurableTempAsync(temp, NoBomUtf8.GetBytes(content), token);

    internal static async Task<string> RunAtomicReplacementSmokeAsync()
    {
        string directory = Path.Combine(Path.GetTempPath(),
            "spanky-atomic-smoke-" + Guid.NewGuid().ToString("N"));
        string target = Path.Combine(directory, "health-fixture.json");
        string legacyBackup = target + ".bak";
        Directory.CreateDirectory(directory);
        return await RunAtomicReplacementSmokeAsyncPhase(directory, target, legacyBackup);
    }

    // Reuse the same bounded atomic replace policy for completed, same-volume
    // streamed artifacts such as large registry exports.
    internal static void Replace(string temp, string path)
    {
        if (RustNativeCore.TryAtomicReplaceFile(temp, path))
            return;

        // An atomic replace does not need a backup: our former fixed ".bak"
        // filename could clobber an existing file or race another writer.
        // Retrying the *atomic* operation first also avoids noisy logs and
        // degraded overwrite fallback for transient cross-process read locks.
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (File.Exists(path))
                    File.Replace(temp, path, null, true);
                else
                    File.Move(temp, path);
                return;
            }
            catch (PlatformNotSupportedException)
            {
                break;
            }
            catch (UnauthorizedAccessException) when (attempt < 3)
            {
                Thread.Sleep(20 + attempt * 30);
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(20 + attempt * 30);
            }
            catch (UnauthorizedAccessException)
            {
                break;
            }
            catch (IOException)
            {
                break;
            }
        }

        // File.Replace is not supported by every filesystem. Preserve the
        // previous overwrite-rename compatibility path, but only as a last
        // resort and with a bounded wait for transient sharing conflicts.
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                File.Move(temp, path, true);
                return;
            }
            catch (UnauthorizedAccessException) when (attempt < 3)
            {
                Thread.Sleep(20 + attempt * 30);
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(20 + attempt * 30);
            }
        }
    }
}