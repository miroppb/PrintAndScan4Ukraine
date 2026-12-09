using AutoUpdaterDotNET;
using CodingSeb.Localization;
using CodingSeb.Localization.Loaders;
using miroppb;
using PrintAndScan4Ukraine.Command;
using PrintAndScan4Ukraine.Connection;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.Properties;
using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace PrintAndScan4Ukraine.ViewModel
{
	public class MainViewModel : INotifyPropertyChanged
	{
		public event PropertyChangedEventHandler? PropertyChanged;

		protected virtual void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
		{
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
		}


		private readonly IMainDataProvider _mainDataProvider;
		private readonly string? _apiToken;

		public DelegateCommand PrintCommand { get; }
		public DelegateCommand ScanCommand { get; }

		DispatcherTimer CheckinTimer = new();

		public MainViewModel(IMainDataProvider mainDataProvider, string? token = null)
		{
			_apiToken = token;
#if DEBUG
			Libmiroppb.ConfigureLogger(Secrets.LogHostName, "PrintAndScan4Ukraine", Assembly.GetEntryAssembly()!.GetName().Version?.ToString(), environment: "Development");
#else
			Libmiroppb.ConfigureLogger(Secrets.LogHostName, "PrintAndScan4Ukraine", Assembly.GetEntryAssembly()!.GetName().Version?.ToString());
#endif
            LocalizationLoader.Instance.FileLanguageLoaders.Add(new JsonFileLoader());
			var languageDir = Path.Combine(AppContext.BaseDirectory, "Language");
			if (Directory.Exists(languageDir))
				LocalizationLoader.Instance.AddDirectory(languageDir);

			_mainDataProvider = mainDataProvider;
			PrintCommand = new DelegateCommand(ClickPrint, () => CanPrint);
			ScanCommand = new DelegateCommand(ClickScan, () => CanScan);

			IsOnline = InternetAvailability.IsInternetAvailable();

			// Do not block the UI thread on a network call in the constructor.
			// The window can appear immediately; commands stay disabled until the
			// access check finishes.
			_ = InitializeAsync();
		}

		private async Task InitializeAsync()
		{
			try
			{
				await GetAccessAsync().ConfigureAwait(true);

				Loc.Instance.CurrentLanguage = AppSettingsManager.GetLanguage() ?? Loc.Instance.CurrentLanguage;
				if (!CurrentUser.Lang.Contains("en") && Loc.Instance.CurrentLanguage == "en")
				{
					if (MessageBox.Show("Мы обнаружили что ваш язык не английский. Поменять на русский?", "", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
					{
						Loc.Instance.CurrentLanguage = "ru";
						AppSettingsManager.SetLanguage("ru");
					}
				}

				var localTimeZone = TimeZoneInfo.Local;
				Libmiroppb.Log($"Current timezone is: {localTimeZone.DisplayName} and time is: {DateTime.Now}");

				SetupHeartbeatTimer();

				// Subscribe before starting; an immediate result must not be missed.
				AutoUpdater.CheckForUpdateEvent -= AutoUpdaterOnCheckForUpdateEvent;
				AutoUpdater.CheckForUpdateEvent += AutoUpdaterOnCheckForUpdateEvent;
				AutoUpdater.Start(Secrets.GetUpdateURL()); // check even if the user never opens Scan
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception during startup initialization");
			}
			finally
			{
				IsInitializing = false;
			}
		}

		private async void AutoUpdaterOnCheckForUpdateEvent(UpdateInfoEventArgs args)
		{
			try
			{
				if (args.Error == null)
				{
					if (args.IsUpdateAvailable)
					{
						if (args.Mandatory.Value)
						{
							MessageBox.Show($"{Loc.Tr("PAS4U.MainWindow.Update", "A mandatory update is available. The application will now update and restart.")}");
							AutoUpdater.ShowUpdateForm(args);
							CloseApplication();
						}
						else
						{
							AutoUpdater.ShowUpdateForm(args);
						}
					}
				}
				else
				{
					// Only log and upload the error if the update-server is offline, but do not show the error message to the user
					Libmiroppb.Log($"Error Checking for Update: {args.Error.Message}");

					// Do not show the error message if the update-server is offline (e.g., network error, server not found)
					if (args.Error is not System.Net.WebException)
					{
						MessageBox.Show($"Error checking for update: {args.Error.Message}");
					}
				}
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception handling an update check result");
			}
		}

		private void CloseApplication()
		{
			Application.Current.Shutdown();
		}

		private void SetupHeartbeatTimer()
		{
			Libmiroppb.Log("Setting up heartbeat every 1 minute");
			CheckinTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
			CheckinTimer.Tick += async (sender, e) =>
			{
				try
				{
					await _mainDataProvider.Heartbeat(CurrentUser);
				}
				catch (Exception ex)
				{
					Libmiroppb.Log(ex, "Exception in Heartbeat timer");
				}
			};
			CheckinTimer.Start();
		}

		private void ClickScan()
		{
			isVisible = false;
			ScanWindow win = new();
			win.ShowDialog();
			isVisible = true;
		}

		private void ClickPrint()
		{
			isVisible = false;
			PrintWindow win = new();
			win.ShowDialog();
			isVisible = true;
		}

		private bool _IsOnline = true;
		public bool IsOnline
		{
			get => _IsOnline;
			set
			{
				_IsOnline = value;
				RaisePropertyChanged();
			}
		}

		private bool _isInitializing = true;
		public bool IsInitializing
		{
			get => _isInitializing;
			set
			{
				if (_isInitializing == value) return;
				_isInitializing = value;
				RaisePropertyChanged();
				PrintCommand.RaiseCanExecuteChanged();
				ScanCommand.RaiseCanExecuteChanged();
			}
		}


		private bool _isVisible = true;

		public bool isVisible
		{
			get => _isVisible;
			set
			{
				_isVisible = value;
				RaisePropertyChanged();
			}
		}


		private static Users? _CurrentUser = new() { Access = Access.None };

		public Users CurrentUser
		{
			get => _CurrentUser!;
			set
			{
				_CurrentUser = value;
				PrintCommand.RaiseCanExecuteChanged();
				ScanCommand.RaiseCanExecuteChanged();
				RaisePropertyChanged();
			}
		}
		public static Users GetUser() => _CurrentUser!;

		public bool CanPrint => !IsInitializing && CurrentUser.Access.HasFlag(Access.Print);

		// Scan stays available to everyone once initialization finishes; individual
		// fields are hidden by access level inside PackagesViewModel.
		public bool CanScan => !IsInitializing;

		public async Task GetAccessAsync()
		{
			if (IsOnline)
				CurrentUser = await _mainDataProvider.GetUserFromComputerNameAsync(Environment.MachineName).ConfigureAwait(true);
			else
				CurrentUser.Access = Access.None;

			if (CurrentUser.Access == Access.None)
				MessageBox.Show(Loc.Tr("PAS4U.NoAccess", "You don't have any access to this application, or you're offline. Please contact your administrator."));
		}

	}
}
