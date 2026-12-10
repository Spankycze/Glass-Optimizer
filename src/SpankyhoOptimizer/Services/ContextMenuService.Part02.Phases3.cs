using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ContextMenuService
{

    private static void SetCommandAtPhase(string path, string label, string command, bool enabled, bool elevated, bool before)
    {
        try
        {
            if (!enabled) Registry.CurrentUser.DeleteSubKeyTree(path, false);
            else
            {
                using var k = Registry.CurrentUser.CreateSubKey(path);
                k?.SetValue(null, label, RegistryValueKind.String);
                k?.SetValue("MUIVerb", label, RegistryValueKind.String);
                k?.DeleteValue("Extended", false);
                if (elevated) k?.SetValue("HasLUAShield", "", RegistryValueKind.String);
                else k?.DeleteValue("HasLUAShield", false);
                using var cmd = Registry.CurrentUser.CreateSubKey(path + @"\command");
                cmd?.SetValue(null, command, RegistryValueKind.String);
            }
            if (CommandEnabledAt(path) != enabled) throw new InvalidOperationException("Read-back položky kontextového menu nesouhlasí.");
        }
        catch
        {
            if (!before) Registry.CurrentUser.DeleteSubKeyTree(path, false);
            else
            {
                using var k = Registry.CurrentUser.CreateSubKey(path);
                k?.SetValue(null, label, RegistryValueKind.String);
                k?.SetValue("MUIVerb", label, RegistryValueKind.String);
                k?.DeleteValue("Extended", false);
                if (elevated) k?.SetValue("HasLUAShield", "", RegistryValueKind.String);
                else k?.DeleteValue("HasLUAShield", false);
                using var cmd = Registry.CurrentUser.CreateSubKey(path + @"\command");
                cmd?.SetValue(null, command, RegistryValueKind.String);
            }
            throw;
        }
    }
}
