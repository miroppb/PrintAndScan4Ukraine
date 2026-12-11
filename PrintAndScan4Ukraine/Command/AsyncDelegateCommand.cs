using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;

namespace PrintAndScan4Ukraine.Command
{
    /// <summary>
    /// ICommand wrapper for asynchronous handlers. It keeps the UI thread
    /// responsive, prevents re-entry while an operation is running and routes
    /// every exception to a single hook instead of letting it escape an
    /// <c>async void</c> handler.
    /// </summary>
    public sealed class AsyncDelegateCommand : ICommand
    {
        private readonly Func<object?, Task> _execute;
        private readonly Func<bool>? _canExecute;
        private readonly Action<Exception>? _onError;

        private bool _isExecuting;
        private CancellationTokenSource? _cts;

        public AsyncDelegateCommand(Func<Task> execute, Func<bool>? canExecute = null, Action<Exception>? onError = null)
            : this(_ => execute(), canExecute, onError)
        {
            ArgumentNullException.ThrowIfNull(execute);
        }

        public AsyncDelegateCommand(Func<object?, Task> execute, Func<bool>? canExecute = null, Action<Exception>? onError = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
            _onError = onError;
        }

        public event EventHandler? CanExecuteChanged;

        /// <summary>True while the command's handler is running.</summary>
        public bool IsExecuting => _isExecuting;

        public bool CanExecute(object? parameter)
            => !_isExecuting && (_canExecute?.Invoke() ?? true);

        /// <summary>
        /// ICommand requires a void Execute. Starting the task here (instead of
        /// an async void method) means failures always flow back to the command.
        /// </summary>
        public void Execute(object? parameter) => _ = ExecuteAsync(parameter);

        /// <summary>
        /// Runs the handler and observes its exceptions. Exposed so callers
        /// (and tests) can await a command deliberately.
        /// </summary>
        public async Task ExecuteAsync(object? parameter = null)
        {
            if (_isExecuting)
                return;

            _isExecuting = true;
            _cts = new CancellationTokenSource();
            RaiseCanExecuteChanged();

            try
            {
                await _execute(parameter).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // Cancellation is an expected outcome, not an error.
            }
            catch (Exception ex)
            {
                _onError?.Invoke(ex);
            }
            finally
            {
                var cts = _cts;
                _cts = null;
                try { cts?.Dispose(); } catch (ObjectDisposedException) { }
                _isExecuting = false;
                RaiseCanExecuteChanged();
            }
        }

        /// <summary>Cancels the currently running handler, if it supports it.</summary>
        public void Cancel()
        {
            try
            {
                _cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}
