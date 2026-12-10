using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class ArchiveSafetyService
{

    internal static string RunExtractedTreeSmokePhase(string parent, string root)
    {
        try
        {
            File.WriteAllText(Path.Combine(root, "drivers", "setup.exe"), "safe test fixture");
            ValidateExtractedTree(root);
            // Symbolic-link creation may be restricted by Windows policy.
            // Exercise the real filesystem reparse guard when permitted.
            bool linkTested = false;
            string outside = Path.Combine(parent, "outside-fixture.txt");
            File.WriteAllText(outside, "outside the extraction root");
            string link = Path.Combine(root, "link-to-outside.txt");
            try
            {
                File.CreateSymbolicLink(link, outside);
                linkTested = true;
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            catch (PlatformNotSupportedException) { }

            if (linkTested)
            {
                bool rejected = false;
                try { ValidateExtractedTree(root); }
                catch (InvalidDataException) { rejected = true; }
                if (!rejected)
                    throw new InvalidOperationException("Extracted archive followed a file symlink outside its root.");
            }
            return "ARCHIVE_TREE_SMOKE_OK normalTree=true symlinkChecked=" + linkTested;
        }
        finally
        {
            try { Directory.Delete(parent, recursive: true); } catch { }
        }
    }
}
