namespace SpankyhoOptimizer.Services;

// AppliedDword is the DWORD this application verified after writing it, so a
// later restore can tell its own value from a foreign one. Null means the
// applied value was never proven and nothing may be deleted as app-owned.
public sealed record RegistryBackupValue(string Key, string Hive, string Path, string Name, bool Existed, string Kind, string? ValueBase64, bool? KeyExisted = null, int? AppliedDword = null);
