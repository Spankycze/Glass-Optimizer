using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{
    private const uint TweakJournalPolicyAbi = 0x000D9000;

    internal const int TweakCoreExecUnsupported = 0;
    internal const int TweakCoreExecNotApplied = 1;
    internal const int TweakCoreExecApplied = 2;
    internal const int TweakCoreExecFailed = 3;
    internal const int TweakCoreExecRequiresRestart = 4;
    internal const int TweakCoreExecRequiresElevation = 5;

    internal const int TweakCoreInvalidateUnsupported = 0;
    internal const int TweakCoreInvalidateRequiresElevation = 1;
    internal const int TweakCoreInvalidateFailed = 2;

    internal const int TweakCoreRollbackFlagMatchedPrevious = 1 << 0;
    internal const int TweakCoreRollbackFlagSyncPending = 1 << 1;

    internal const int TweakCoreRestoreResyncFlagUserRestaged = 1 << 0;
    internal const int TweakCoreRestoreResyncFlagSyncPending = 1 << 1;
    internal const int TweakCoreRestoreResyncFlagCancelledStatus = 1 << 2;

    internal const int JournalDecodeOk = 0;
    internal const int JournalDecodeBufferTooSmall = 1;
    internal const int JournalDecodeMalformedUnicode = 2;

    internal const int PresetValidateOk = 0;
    internal const int PresetValidateInvalidExclusion = 1;

    internal const int PresetNormalizeOk = 0;
    internal const int PresetNormalizeBufferTooSmall = 1;


}
