using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class WriteAheadTransactionService
{

    public static WriteAheadRecoveryAttention ReadRecoveryAttentionPhase(int pending, int recoveryFailed, int rollbackFailed, int failed, int pendingRestart, int unreadable)
    {
        foreach (string file in Directory.EnumerateFiles(Root, "*.json"))
        {
            try
            {
                string state = ParseTransactionDocument(
                    Path.GetFileName(file), File.ReadAllText(file)).State;
                switch (state)
                {
                    case "Pending": pending++; break;
                    case "RecoveryFailed": recoveryFailed++; break;
                    case "RollbackFailed": rollbackFailed++; break;
                    case "Failed": failed++; break;
                    case "PendingRestart": pendingRestart++; break;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or
                UnauthorizedAccessException or JsonException or ArgumentException)
            {
                unreadable++;
                LogService.Error("transaction",
                    "WRITE_AHEAD_ATTENTION_UNREADABLE file=" +
                    Path.GetFileName(file), ex);
            }
        }
        return new WriteAheadRecoveryAttention(
            pending, recoveryFailed, rollbackFailed,
            failed, pendingRestart, unreadable);
    }
}
