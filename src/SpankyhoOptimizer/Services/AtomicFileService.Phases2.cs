using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class AtomicFileService
{

    internal static void ReplacePhase(string temp, string path)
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

