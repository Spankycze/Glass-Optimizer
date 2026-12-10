using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public static partial class UserFeatureProfileService
{

    private static ReusableFileMetadata CheckFeatureProfileAtomicReplaceCasesPhase(string path, string goodJson, DateTime sharedWriteTime, ReusableFileMetadata cachedMetadata, FileMetadataStamp beforeReplacement, string nextJson)
    {
            using (var heldReader = new FileStream(path, FileMode.Open,
                FileAccess.Read, ProfileReadShare))
            {
                AtomicFileService.WriteText(path, nextJson);
                using var oldBytes = new MemoryStream();
                heldReader.CopyTo(oldBytes);
                if (!oldBytes.ToArray().SequenceEqual(Encoding.UTF8.GetBytes(goodJson)))
                    throw new InvalidOperationException(
                        "Atomic preference replacement changed bytes in an active reader.");
            }
            File.SetLastWriteTimeUtc(path, sharedWriteTime);
            FileMetadataStamp afterReplacement = cachedMetadata.Read();
            if (!beforeReplacement.Exists ||
                beforeReplacement.Length != afterReplacement.Length ||
                beforeReplacement.LastWriteUtc != afterReplacement.LastWriteUtc ||
                beforeReplacement.FileIdentity == 0 ||
                afterReplacement.FileIdentity == 0 ||
                beforeReplacement.FileIdentity == afterReplacement.FileIdentity ||
                beforeReplacement == afterReplacement ||
                !ReadProfileFromPath(path).Keeps("gpu"))
                throw new InvalidOperationException(
                    "Same-length/same-mtime external preference update was not detected.");
        return cachedMetadata;
    }
}
