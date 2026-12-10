using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

internal static partial class AuthenticodeVerifier
{

    private static bool TryVerifyManagedPhase(
        string path, string expectedSubjectFragment, out string detail)
    {
        detail = string.Empty;
        var fileInfo = new WinTrustFileInfo
        {
            CbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
            FilePath = Path.GetFullPath(path),
            FileHandle = IntPtr.Zero,
            KnownSubject = IntPtr.Zero
        };

        IntPtr fileInfoPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        Guid action = GenericVerifyV2;
        var trustData = new WinTrustData
        {
            CbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
            UiChoice = WtdUiNone,
            RevocationChecks = WtdRevokeWholeChain,
            UnionChoice = WtdChoiceFile,
            FileInfo = fileInfoPtr,
            StateAction = WtdStateActionVerify
        };

        try
        {
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);
            uint trustStatus = WinVerifyTrust(new IntPtr(-1), ref action, ref trustData);
            if (trustStatus != 0)
            {
                detail = $"WinVerifyTrust selhal: 0x{trustStatus:X8}.";
                return false;
            }

            return AcceptSigner(ReadSignerSubject(trustData.StateData), expectedSubjectFragment, out detail);
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return false;
        }
        finally
        {
            if (trustData.StateData != IntPtr.Zero)
            {
                try
                {
                    trustData.StateAction = WtdStateActionClose;
                    _ = WinVerifyTrust(new IntPtr(-1), ref action, ref trustData);
                }
                catch { }
            }
            try { Marshal.DestroyStructure<WinTrustFileInfo>(fileInfoPtr); } catch { }
            Marshal.FreeHGlobal(fileInfoPtr);
        }
    }
}

