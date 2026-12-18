using Microsoft.Extensions.DependencyInjection;
using miroppb;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Properties;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace PrintAndScan4Ukraine
{
	/// <summary>
	/// Interaction logic for App.xaml
	/// </summary>
	public partial class App : Application
	{
		private static Mutex? _mutex;
		private ServiceProvider? _services;

		// Ties every log line and crash report from this run together.
		private static readonly string CorrelationId = Guid.NewGuid().ToString("N");

		/// <summary> 
		/// Sets the foreground window. 
		/// </summary> 
		/// <param name="hWnd">Window handle to bring to front.</param> 
		/// <returns></returns> 
		[DllImport("user32.dll")]
		[return: MarshalAs(UnmanagedType.Bool)]
		static extern bool SetForegroundWindow(IntPtr hWnd);

		protected override void OnStartup(StartupEventArgs e)
		{
			// Last-resort handlers: log the full chain and keep the UI alive for
			// recoverable errors instead of crashing with only an outer message.
			DispatcherUnhandledException += OnDispatcherUnhandledException;
			AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
			TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

			const string appName = "PrintAndScan4Ukraine";
			bool createdNew;

			// Try to create a mutex to ensure only one instance of the app is running
			_mutex = new Mutex(true, appName, out createdNew);

			if (!createdNew)
			{
				// If the app is already running, prompt the user
				var result = MessageBox.Show("App is already running. Do you want to close it?", "", MessageBoxButton.YesNo);

				if (result == MessageBoxResult.Yes)
				{
					// Signal the running instance to close gracefully, don't forcefully kill
					NotifyExistingInstanceToShutdown(appName);
				}
				else
				{
					// Bring the existing instance to the foreground instead of launching a new one
					BringRunningInstanceToForeground();
				}

				// Exit the new instance since the app is already running
				Current.Shutdown();
				return;
			}

			MonitorForShutdownSignal();

			// Continue with normal startup if no other instance is running
			base.OnStartup(e);

			// Load the user's language before any window (and therefore any
			// localized text) is created.
			var savedLanguage = AppSettingsManager.GetLanguage();
			if (!string.IsNullOrWhiteSpace(savedLanguage))
				CodingSeb.Localization.Loc.Instance.CurrentLanguage = savedLanguage;
			else
				AppSettingsManager.SetLanguage(CodingSeb.Localization.Loc.Instance.CurrentLanguage ?? "en");

			_services = AppServices.Build();

			var mainWindow = _services.GetRequiredService<MainWindow>();
			MainWindow = mainWindow;
			mainWindow.Show();

			try
			{
				var elapsed = DateTime.Now - Process.GetCurrentProcess().StartTime;
				Libmiroppb.Log($"Startup completed in {elapsed.TotalMilliseconds:F0} ms");
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Could not measure startup time");
			}
		}

		protected override void OnExit(ExitEventArgs e)
		{
			_services?.Dispose();
			base.OnExit(e);
		}

		private static string LogContext =>
			$"correlationId={CorrelationId} version={typeof(App).Assembly.GetName().Version} " +
			$"user={Environment.UserName} machine={Environment.MachineName}";

		/// <summary>
		/// Logs every exception in the chain separately: the structured loggers
		/// only show the outer message, which hides the real cause.
		/// </summary>
		private static void LogExceptionChain(Exception? exception, string source)
		{
			for (var current = exception; current != null; current = current.InnerException)
			{
				Libmiroppb.Log($"{source} [{LogContext}] {current.GetType().FullName}: {current.Message}");
				if (!string.IsNullOrWhiteSpace(current.StackTrace))
					Libmiroppb.Log($"{source} stack: {current.StackTrace}");
			}

			if (exception != null)
				Libmiroppb.Log(exception, $"{source} [{LogContext}]");
		}

		private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
		{
			LogExceptionChain(e.Exception, "DispatcherUnhandledException");

			MessageBox.Show(
				"An unexpected error occurred. The details were written to the log. " +
				"You can usually keep working, but please save your work and restart if the window stops responding.",
				"Print & Scan",
				MessageBoxButton.OK,
				MessageBoxImage.Error);

			// Keep the application alive for recoverable UI exceptions.
			e.Handled = true;
		}

		private static void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
		{
			LogExceptionChain(e.ExceptionObject as Exception,
				$"AppDomain.UnhandledException terminating={e.IsTerminating}");
		}

		private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
		{
			LogExceptionChain(e.Exception, "TaskScheduler.UnobservedTaskException");
			e.SetObserved();
		}

		private void NotifyExistingInstanceToShutdown(string appName)
		{
			// Set the shutdown event to signal the existing instance
			var shutdownEvent = new EventWaitHandle(false, EventResetMode.ManualReset, "PrintAndScan4Ukraine_ShutdownEvent");
			shutdownEvent.Set(); // Signal the running instance to shut down gracefully.
		}

		private void BringRunningInstanceToForeground()
		{
			// Find the running process and bring its main window to the front
			Process current = Process.GetCurrentProcess();
			foreach (Process process in Process.GetProcessesByName(current.ProcessName))
			{
				if (process.Id != current.Id)
				{
					SetForegroundWindow(process.MainWindowHandle);
					break;
				}
			}
		}
		public static void MonitorForShutdownSignal()
		{
			var shutdownEvent = new EventWaitHandle(false, EventResetMode.ManualReset, "PrintAndScan4Ukraine_ShutdownEvent");

			Task.Run(() =>
			{
				// Wait until the shutdown event is signaled
				shutdownEvent.WaitOne();

				// Gracefully shut down the application
				Current.Dispatcher.Invoke(() =>
				{
					Current.Shutdown();
				});
			});
		}
	}
}
