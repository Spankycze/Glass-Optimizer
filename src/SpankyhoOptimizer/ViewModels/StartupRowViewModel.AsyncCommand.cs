using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Input;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer.ViewModels;

public sealed partial class StartupRowViewModel : INotifyPropertyChanged
{

    private sealed class AsyncCommand : ICommand
    {
        private readonly Func<Task> _execute;
        private readonly Func<bool> _canExecute;
        private bool _running;

        internal AsyncCommand(Func<Task> execute, Func<bool> canExecute)
        {
            _execute = execute;
            _canExecute = canExecute;
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter) => !_running && _canExecute();

        public void Execute(object? parameter)
        {
            if (!CanExecute(parameter)) return;
            _ = ExecuteAsync();
        }

        private async Task ExecuteAsync()
        {
            _running = true;
            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            try { await _execute().ConfigureAwait(true); }
            catch (Exception ex)
            {
                // The command callback reports the failure to the user; this
                // catch only keeps a fire-and-forget command from crashing WinUI.
                LogService.Error("startup", "Startup delete command failed", ex);
            }
            finally
            {
                _running = false;
                CanExecuteChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }
}

