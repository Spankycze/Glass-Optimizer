using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public enum AppThemePreference
{
    System,
    Light,
    Dark,
    SolidDark,
    MidnightBlue,
    PurpleAccent,
    CyanTech,
    RedPerformance
}

public static class AppThemeService
{
    private const string SettingsKey = @"Software\SpankyhoOptimizer\UI";

    public static AppThemePreference Normalize(AppThemePreference mode) =>
        System.Enum.IsDefined(mode) ? mode : AppThemePreference.Dark;

    public static AppThemePreference LoadPreference()
    {
        try
        {
            // The native point read answers this one value with a single key open
            // and query; no answer from it leaves the reader below in charge.
            RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
                RegistryHive.CurrentUser, RegistryView.Registry64, SettingsKey, "Theme");
            if (reading is { } answer)
            {
                string nativeRaw = answer.Present ? answer.Value?.ToString() ?? string.Empty : string.Empty;
                if (System.Enum.TryParse<AppThemePreference>(nativeRaw, true, out var nativeMode))
                    return Normalize(nativeMode);
                return AppThemePreference.Dark;
            }
            using var key = Registry.CurrentUser.OpenSubKey(SettingsKey);
            var raw = key?.GetValue("Theme")?.ToString();
            if (System.Enum.TryParse<AppThemePreference>(raw, true, out var mode)) return Normalize(mode);
        }
        catch (System.Exception ex)
        {
            LogService.Error("theme", "Theme preference load failed", ex);
        }
        return AppThemePreference.Dark;
    }

    public static void SavePreference(AppThemePreference mode)
    {
        try
        {
            mode = Normalize(mode);
            using var key = Registry.CurrentUser.CreateSubKey(SettingsKey, true);
            key?.SetValue("Theme", mode.ToString(), RegistryValueKind.String);
        }
        catch (System.Exception ex)
        {
            LogService.Error("theme", "Theme preference save failed", ex);
        }
    }

    public static bool ResolveDark(AppThemePreference mode)
    {
        return mode switch
        {
            AppThemePreference.Light => false,
            AppThemePreference.System => IsWindowsDarkMode(),
            _ => true
        };
    }

    public static bool IsWindowsDarkMode()
    {
        try
        {
            // Both probes below ask one key for one DWORD, which the native point
            // read answers with a single key open and query. A missing value is a
            // real answer there and stays the same verdict as here.
            RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
                RegistryHive.CurrentUser, RegistryView.Registry64,
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme");
            if (reading is { } answer) return answer.Present && answer.Value is int n && n == 0;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int i && i == 0;
        }
        catch { return false; }
    }

    public static bool IsWindowsTransparencyEnabled()
    {
        try
        {
            // Absence and a non-DWORD both mean transparency is on, exactly as the
            // managed reader below reports them, so the native answer needs no
            // second interpretation.
            RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
                RegistryHive.CurrentUser, RegistryView.Registry64,
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency");
            if (reading is { } answer)
                return !answer.Present || answer.Value is not int native || native != 0;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("EnableTransparency");
            return value is not int i || i != 0;
        }
        catch { return true; }
    }
}
