using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.ServiceProcess;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class RustNativeCore
{

    internal static IReadOnlyList<AudioEndpointId>? TryReadAudioEndpointsPhase(CancellationToken token, int[] cancelBox, GCHandle pinned, CancellationTokenRegistration registration)
    {
        try
        {
            if (token.CanBeCanceled)
                registration = token.Register(
                    static state => Volatile.Write(ref ((int[])state!)[0], 1), cancelBox);
            bool read = TryReadUtf8Snapshot(
                (buffer, capacity) => spanky_audio_endpoint_ids_utf8(
                    pinned.AddrOfPinnedObject(), buffer, capacity),
                ref _audioEndpointIdsHint, 1024 * 1024, out byte[] bytes);
            token.ThrowIfCancellationRequested();
            if (!read) return null;

            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.Length == 0) return Array.Empty<AudioEndpointId>();
            if (!text.EndsWith('\n')) return null;
            string[] lines = text[..^1].Split('\n');
            if (lines.Length > 4096) return null;
            var endpoints = new List<AudioEndpointId>(lines.Length);
            foreach (string line in lines)
            {
                token.ThrowIfCancellationRequested();
                string[] cells = line.Split('\t');
                if (cells.Length != 2 || (cells[0] != "R" && cells[0] != "C")) return null;
                string? id = DecodeCell(cells[1]);
                if (string.IsNullOrEmpty(id) || id.Length > 255 || id.Contains('\\') ||
                    id.Any(char.IsControl) || !Guid.TryParse(id, out _))
                    return null;
                endpoints.Add(new AudioEndpointId(cells[0][0] == 'R', id!));
            }
            return endpoints;
        }
        catch (EntryPointNotFoundException) { return null; }
        catch (DllNotFoundException) { _available = false; return null; }
        catch (BadImageFormatException) { _available = false; return null; }
        catch (System.Text.DecoderFallbackException) { return null; }
        finally
        {
            registration.Dispose();
            pinned.Free();
        }
    }
}
