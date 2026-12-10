using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsActions
{

    public static async Task<bool> CreateRestorePointAsyncPhase(string description = "Spankyho Optimizer")
    {
        try
        {
            return await Task.Run(delegate
            {
                long createdMs;
                uint returnValue;
                ManagementScope managementScope = new ManagementScope("\\\\.\\root\\default");
                managementScope.Connect();
                using (ManagementClass managementClass = new ManagementClass(managementScope, new ManagementPath("SystemRestore"), null))
                using (ManagementBaseObject managementBaseObject = managementClass.GetMethodParameters("CreateRestorePoint"))
                {
                    managementBaseObject["Description"] = description;
                    managementBaseObject["RestorePointType"] = 12u;
                    managementBaseObject["EventType"] = 100u;
                    createdMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    using ManagementBaseObject managementResult = managementClass.InvokeMethod("CreateRestorePoint", managementBaseObject, null);
                    returnValue = Convert.ToUInt32(managementResult?["ReturnValue"] ?? ((object)1u));
                }
                if (returnValue != 0)
                {
                    LogService.Info("restore", $"RESTORE_CREATE_REJECTED ret={returnValue}");
                    return false;
                }
                return ConfirmRestorePointRecord(description, createdMs);
            });
        }
        catch (Exception ex)
        {
            LogService.Error("Create restore point", ex);
            return false;
        }
    }
}

