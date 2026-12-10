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

    internal void ShutdownActiveOperations()

    {

        CancelActiveProgressOperationForNavigation();

    }

    private void CancelActiveProgressOperationForNavigation()

    {

        Action? close = null;

        lock (_progressOperationSync)

        {

            try { _activeProgressCts?.Cancel(); }

            catch (ObjectDisposedException) { }

            close = _activeProgressClose;

        }



        try { close?.Invoke(); }

        catch (ObjectDisposedException) { }

    }

    private async Task<bool> RunCancellableWithProgressAsync(

        string title,

        string status,

        Func<CancellationToken, Task> work)

    {

        var result = await RunCancellableWithProgressAsync<object?>(

            title, status, async token => { await work(token); return null; });

        return result.Completed;

    }
}
