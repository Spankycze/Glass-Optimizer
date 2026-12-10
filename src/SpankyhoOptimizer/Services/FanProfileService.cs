using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed record FanProfile
{
    public int TargetRpm { get; init; } = 1100;
    public bool MotherboardPwm { get; init; }
    public bool ArgbSync { get; init; }
    public string EffectName { get; init; } = "Static";
    public byte EffectMode { get; init; } = 0x01;
    public byte EffectSpeed { get; init; } = 0x01;
    public byte EffectDirection { get; init; }
    public string HexColor { get; init; } = "#5A00FF";
    public int BrightnessPercent { get; init; } = 100;

    public bool AutoCurveEnabled { get; init; }
    public int CurveTemp1 { get; init; } = 40;
    public int CurveRpm1 { get; init; } = 700;
    public int CurveTemp2 { get; init; } = 55;
    public int CurveRpm2 { get; init; } = 1000;
    public int CurveTemp3 { get; init; } = 70;
    public int CurveRpm3 { get; init; } = 1500;
    public int CurveTemp4 { get; init; } = 82;
    public int CurveRpm4 { get; init; } = 2100;

    public int[] ChannelTargetRpms { get; init; } = { 1100, 1100, 1100, 1100 };
    public bool[] ChannelCurveEnabled { get; init; } = { false, false, false, false };
    public int[] ChannelCurveRpm1 { get; init; } = { 700, 700, 700, 700 };
    public int[] ChannelCurveRpm2 { get; init; } = { 1000, 1000, 1000, 1000 };
    public int[] ChannelCurveRpm3 { get; init; } = { 1500, 1500, 1500, 1500 };
    public int[] ChannelCurveRpm4 { get; init; } = { 2100, 2100, 2100, 2100 };
    public string[] ChannelRgbHex { get; init; } = { "#5A00FF", "#5A00FF", "#5A00FF", "#5A00FF" };
    public int[] ChannelMaxRpms { get; init; } = { 2100, 2100, 2100, 2100 };
    public int[] ChannelFanCounts { get; init; } = { 0, 0, 0, 0 };

    public bool CpuTempTargetEnabled { get; init; }
    public int CpuTempTargetC { get; init; } = 65;
    public bool AiSmartRuntimeEnabled { get; init; } = true;
}

public sealed record FanAgentHealth(
    DateTime UpdatedUtc,
    int ProcessId,
    string Version,
    bool Healthy,
    bool HidOk,
    DateTime? LastHidSuccessUtc,
    string? LastError,
    double? CpuTempC,
    int[] Rpms,
    bool Auto65,
    string PowerMode,
    bool GameActive,
    bool RealIdle,
    double LoadPercent,
    double? PackagePowerW,
    double? EffectiveClockMHz,
    bool AiEnabled,
    string AiMode,
    double AiAnomalyScore,
    double AiConfidence,
    double AiPredictedTemp10s,
    string AiPrediction,
    string AiLearnedBaseline,
    string AiLastAction,
    string AiGamePhase);

public static partial class FanProfileService
{
    private const string RunValueName = "Spankyho Fan Agent";
    private const string AiRunValueName = "Glass Optimizer AI Agent";
    private const string WatchdogRunValueName = "Spankyho Fan Watchdog";
    private const string AgentTaskName = "SpankyhoOptimizer-FanAgent";
    private const string AgentMutexName = @"Local\SpankyhoOptimizer.FanAgent.SingleInstance";
    private const string AiAgentMutexName = @"Local\SpankyhoOptimizer.AiAgent.SingleInstance";
    private const string ProfileWriteMutexName = @"Local\SpankyhoOptimizer.FanProfile.AtomicSave";
    private static long _nextStartupRegistrationCheckUptimeMs;
    private static int _startupRegistrationCheckRunning;
    internal static bool StartupRegistrationDue(long nowUptimeMs, long nextCheckUptimeMs) =>
        nextCheckUptimeMs <= 0 || nowUptimeMs >= nextCheckUptimeMs;
    private static readonly string AgentAssemblyVersion = typeof(FanProfileService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    private static readonly FanAgentRuntimePathSet RuntimePaths = FanAgentRuntimePaths.Create(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    private static readonly string HeartbeatPath = RuntimePaths.HeartbeatPath;
    private static readonly string AgentVersionPath = RuntimePaths.VersionPath;
    private static readonly string AgentRestartRequestPath = RuntimePaths.RestartRequestPath;
    private static readonly string AgentHealthPath = RuntimePaths.HealthPath;
    // Heartbeat and health now use the shared atomic writer, which builds its
    // own unique temp name per call; no fixed ".tmp" path is needed here.
    private static readonly string? HeartbeatDirectory = Path.GetDirectoryName(HeartbeatPath);
    private static readonly string StateDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpankyhoOptimizer");
    private static readonly string StatePath = Path.Combine(StateDirectory, "fan-profile.json");
    private static readonly ReusableFileMetadata ProfileMetadata = new(StatePath);
    private static readonly ReusableFileMetadata HealthMetadata = new(AgentHealthPath);
    private static readonly object ProfileCacheGate = new();
    private static readonly object HealthCacheGate = new();
    private static FanProfile? _cachedProfile;
    private static DateTime _cachedProfileWriteUtc = DateTime.MinValue;
    private static long _cachedProfileLength = -1;
    private static FanAgentHealth? _cachedHealth;
    private static DateTime _cachedHealthWriteUtc = DateTime.MinValue;
    private static long _cachedHealthLength = -1;
    private static DateTime _lastHeartbeatWriteUtc = DateTime.MinValue;
    private static DateTime _lastHealthWriteUtc = DateTime.MinValue;
    private static DateTime _lastRestartRequestReadErrorUtc = DateTime.MinValue;

    public static FanProfile Default { get; } = new();

    public static FanAgentHealth? ReadHealthStatus()
    {
        try
        {
            lock (HealthCacheGate)
            {
                FileMetadataStamp info = HealthMetadata.Read();
                if (!info.Exists)
                {
                    _cachedHealth = null;
                    _cachedHealthWriteUtc = DateTime.MinValue;
                    _cachedHealthLength = -1;
                    return null;
                }
                if (_cachedHealth != null &&
                    _cachedHealthWriteUtc == info.LastWriteUtc &&
                    _cachedHealthLength == info.Length)
                {
                    return _cachedHealth;
                }

                using var healthStream = new FileStream(AgentHealthPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                _cachedHealth = JsonSerializer.Deserialize(healthStream,
                    FanAgentCompactJsonContext.Default.FanAgentHealth);
                _cachedHealthWriteUtc = info.LastWriteUtc;
                _cachedHealthLength = info.Length;
                return _cachedHealth;
            }
        }
        catch
        {
            lock (HealthCacheGate)
                return _cachedHealth;
        }
    }

    public static FanProfile Load()
    {
        try
        {
            lock (ProfileCacheGate)
            {
                FileMetadataStamp info = ProfileMetadata.Read();
                if (!info.Exists)
                {
                    _cachedProfile = Default;
                    _cachedProfileWriteUtc = DateTime.MinValue;
                    _cachedProfileLength = -1;
                    return _cachedProfile;
                }
                DateTime writeUtc = info.LastWriteUtc;
                long length = info.Length;

                if (_cachedProfile != null &&
                    _cachedProfileWriteUtc == writeUtc &&
                    _cachedProfileLength == length)
                {
                    return _cachedProfile;
                }

                using var profileStream = new FileStream(StatePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                FanProfile? profile = JsonSerializer.Deserialize(profileStream,
                    FanAgentCompactJsonContext.Default.FanProfile);
                _cachedProfile = profile == null ? Default : Normalize(profile);
                _cachedProfileWriteUtc = writeUtc;
                _cachedProfileLength = length;
                return _cachedProfile;
            }
        }
        catch
        {
            lock (ProfileCacheGate)
                return _cachedProfile ?? Default;
        }
    }

    // The UI and tray can both persist profiles. Unique atomic temporary
    // files prevent their writes from colliding on one fixed ".tmp" path.
    // Normalize every profile, preserve the previous file on write failure,
    // and commit the cache only AFTER its durable replacement succeeded.
    internal static FanProfile WriteProfileSnapshot(string path, FanProfile profile)
    {
        FanProfile normalized = Normalize(profile);
        string json = JsonSerializer.Serialize(normalized,
            FanAgentIndentedJsonContext.Default.FanProfile);
        // UI and RuntimeHost are separate OS processes; a C# lock is not
        // enough when both replace the same file. Coordinate the replace
        // (and its backup path) for bounded time across the user session.
        using var writeMutex = new Mutex(false, ProfileWriteMutexName);
        bool acquired;
        try { acquired = writeMutex.WaitOne(TimeSpan.FromSeconds(5)); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired)
            throw new IOException("Fan profile save is busy; existing settings preserved.");
        try
        {
            AtomicFileService.WriteText(path, json);
            return normalized;
        }
        finally { writeMutex.ReleaseMutex(); }
    }

    public static void Save(FanProfile profile)
    {
        // The durable write must NOT hold ProfileCacheGate: it waits up to 5 s
        // on a cross-process mutex, and every UI Load() would stall behind it.
        // The OS mutex already serialises the replace, so the gate is only for
        // the cache fields.
        FanProfile normalized = WriteProfileSnapshot(StatePath, profile);
        profile = normalized;
        lock (ProfileCacheGate)
        {
            // Another process may replace the profile between releasing
            // the OS mutex and inspecting its last-write stamp. Never pair
            // our previous value with another writer's metadata: the next
            // Load must read the actual durable latest file once.
            _cachedProfile = null;
            _cachedProfileWriteUtc = DateTime.MinValue;
            _cachedProfileLength = -1;
        }

        if (!LianLiSlInfinityService.Detect().Present)
        {
            StartAiAgentIfNeeded();
            return;
        }

        EnsureStartupAgentRegistered();
        if (profile.AutoCurveEnabled || Array.IndexOf(profile.ChannelCurveEnabled, true) >= 0 || profile.CpuTempTargetEnabled)
            StartAgentIfNeeded();
    }

    private static string ResolveRuntimeHostPath()
    {
        string version = RuntimeHostStagePath.CurrentVersion;
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string staged = RuntimeHostStagePath.GetHostPath(localAppData, version);
        string candidate = Path.Combine(AppContext.BaseDirectory, "SpankyhoOptimizer.RuntimeHost.exe");
        string current = Environment.ProcessPath ?? string.Empty;

        return RuntimeHostPathPolicy.Resolve(
            staged,
            File.Exists(staged),
            candidate,
            File.Exists(candidate),
            current);
    }

    private static string ResolveMainAppPath()
    {
        string candidate = Path.Combine(AppContext.BaseDirectory, "SpankyhoOptimizer.exe");
        if (File.Exists(candidate))
            return candidate;

        string current = Environment.ProcessPath ?? string.Empty;
        return !string.IsNullOrWhiteSpace(current) &&
               Path.GetFileNameWithoutExtension(current).Equals("SpankyhoOptimizer", StringComparison.OrdinalIgnoreCase)
            ? current
            : TryResolveInstalledMainAppPath();
    }


    // Both GUI update checks and the live watchdog read this externally
    // writable version marker. Never allocate from an unbounded file or
    // interpret malformed version content as a reason to restart fans.
    private const int MaxAgentVersionBytes = 64;


}
