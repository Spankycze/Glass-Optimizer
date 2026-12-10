using System;

using System.Collections.Generic;

using System.Linq;

using System.Threading;

using System.Threading.Tasks;

using Microsoft.UI.Xaml;

using Microsoft.UI.Xaml.Controls;

using Microsoft.UI.Xaml.Input;

using Microsoft.UI.Xaml.Media;

using Microsoft.UI.Text;

using SpankyhoOptimizer.Models;

using SpankyhoOptimizer.Services;


namespace SpankyhoOptimizer;


public sealed partial class MainWindow

{


    private async Task<(bool Completed, T Result)> RunCancellableWithProgressAsync<T>(

        string title,

        string status,

        Func<CancellationToken, Task<T>> work,

        Func<T, bool>? isSuccess = null,

        Func<T, string>? failureStatus = null,

        Action<Action<string>>? liveStatusBinder = null)

    {

        if (!await _progressOperationGate.WaitAsync(0))

        {

            LogService.Info("ui", $"PROGRESS_OPERATION_DUPLICATE_BLOCKED title={title}");

            return (false, default!);

        }


        return await RunCancellableWithProgressCoreAsync(title, status, work, isSuccess, failureStatus, liveStatusBinder);
    }


}

