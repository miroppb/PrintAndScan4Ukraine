using AutoUpdaterDotNET;
using CodingSeb.Localization;
using Microsoft.Win32;
using miroppb;
using PrintAndScan4Ukraine.Connection;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Properties;
using PrintAndScan4Ukraine.ViewModel;
using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace PrintAndScan4Ukraine
{
	/// <summary>
	/// Interaction logic for ScanWindow.xaml
	/// </summary>
	public partial class ScanWindow : Window
	{
		private readonly PackagesViewModel _viewModel;
		private readonly ISessionManager _sessionManager;

		public ScanWindow(PackagesViewModel viewModel, ISessionManager sessionManager)
		{
			InitializeComponent();

			Libmiroppb.Log($"Welcome to Print And (Scan) 4 Ukraine. v{Assembly.GetEntryAssembly()!.GetName().Version}");
			_viewModel = viewModel;
			_sessionManager = sessionManager;
			DataContext = _viewModel;
			Loaded += ScanWindow_Loaded;
			_viewModel.ScrollListBox += ViewModel_ScrollListBox;

			MnuEnglish.IsChecked = Loc.Instance.CurrentLanguage == "en";
			MnuRussian.IsChecked = Loc.Instance.CurrentLanguage == "ru";

			_viewModel.HistoryShown += _viewModel_HistoryShown;
			_viewModel.NewPackageAdded += _viewModel_NewPackageAdded;
			TxtCost.GotFocus += Txt_Int_GotFocus;
			TxtWeight.GotFocus += Txt_Int_GotFocus;

			// Suppress autosave while the user is actively editing recipient fields
			TxtRecipientFName.GotFocus += (s, e) => _viewModel.IsUserEditingField = true;
			TxtRecipientFName.LostFocus += (s, e) => _viewModel.IsUserEditingField = false;
			TxtRecipientAddress.GotFocus += (s, e) => _viewModel.IsUserEditingField = true;
			TxtRecipientAddress.LostFocus += (s, e) => _viewModel.IsUserEditingField = false;
			TxtRecipientPhone.GotFocus += (s, e) => _viewModel.IsUserEditingField = true;
			TxtRecipientPhone.LostFocus += (s, e) => _viewModel.IsUserEditingField = false;

            TxtSenderName.GotFocus += (s, e) => _viewModel.IsUserEditingField = true;
            TxtSenderName.LostFocus += (s, e) => _viewModel.IsUserEditingField = false;

            // History can replace Sender_Name (useful when the scanned name is
            // wrong). Remember where the caret was so the binding update does
            // not leave it at the first character.
            TxtSenderName.SelectionChanged += (s, e) =>
            {
                if (TxtSenderName.IsKeyboardFocused && !_restoreSenderCaret)
                    _senderCaret = TxtSenderName.CaretIndex;
            };
            TxtSenderName.LostKeyboardFocus += (s, e) =>
            {
                _senderCaret = TxtSenderName.CaretIndex;
                // Only restore when focus left the window (dialog opened), not
                // when the user tabbed/clicked into another text field.
                _restoreSenderCaret = e.NewFocus is not TextBox;
            };
            TxtSenderAddress.GotFocus += (s, e) => _viewModel.IsUserEditingField = true;
            TxtSenderAddress.LostFocus += (s, e) => _viewModel.IsUserEditingField = false;
            TxtSenderPhone.GotFocus += (s, e) => _viewModel.IsUserEditingField = true;
            TxtSenderPhone.LostFocus += (s, e) => _viewModel.IsUserEditingField = false;

            LstContents.GotFocus += (s, e) => _viewModel.IsUserEditingField = true;
            LstContents.LostFocus += (s, e) => _viewModel.IsUserEditingField = false;
            TxtCost.GotFocus += (s, e) => _viewModel.IsUserEditingField = true;
            TxtCost.LostFocus += (s, e) => _viewModel.IsUserEditingField = false;
            TxtWeight.GotFocus += (s, e) => _viewModel.IsUserEditingField = true;
            TxtWeight.LostFocus += (s, e) => _viewModel.IsUserEditingField = false;
        }

        private void Txt_Int_GotFocus(object sender, RoutedEventArgs e)
        {
            ((TextBox)sender).SelectAll();
        }

        private void _viewModel_HistoryShown(object? sender, EventArgs e)
        {
            try
            {
                // Never move focus or the caret while the user is typing in a
                // different text field.
                if (Keyboard.FocusedElement is TextBox focused && focused != TxtSenderName)
                    return;

                if (TxtSenderName.IsKeyboardFocused)
                {
                    // History may have replaced the text; put the caret back
                    // where it was instead of leaving it at position 0.
                    if (_restoreSenderCaret && _senderCaret >= 0)
                        TxtSenderName.CaretIndex = Math.Min(_senderCaret, TxtSenderName.Text.Length);
                    _restoreSenderCaret = false;
                    return;
                }

                _restoreSenderCaret = false;
                TxtSenderName.Focus();
                TxtSenderName.CaretIndex = TxtSenderName.Text.Length;
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception restoring focus after history");
            }
        }

        private void _viewModel_NewPackageAdded(object? sender, EventArgs e)
        {
            try
            {
                // The Scan New dialog just closed and focus went back to the
                // field that opened it (often Weight). Move it to Sender Name
                // immediately, before the network save, and ask the later
                // HistoryShown update to keep the caret at the end.
                _senderCaret = int.MaxValue;
                _restoreSenderCaret = true;
                TxtSenderName.Focus();
                TxtSenderName.CaretIndex = TxtSenderName.Text.Length;
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception focusing Sender Name after a scan");
            }
        }

        private void ViewModel_ScrollListBox(object? sender, EventArgs e)
		{
			LstUPCAndNames.ScrollIntoView(_viewModel.SelectedPackage);
		}

		private async void ScanWindow_Loaded(object sender, RoutedEventArgs e)
		{
			try
			{
				_viewModel.IsOnline = InternetAvailability.IsInternetAvailable();
				await Task.Delay(20);
				await _viewModel.LoadAsync();
				SetupUpdater();
				SetupSavingOften();
				SetupReloadingPackages();
				SetupOnlineCheck();
				PreviewKeyDown += ScanWindow_PreviewKeyDown; //iffy

				AutoUpdater.ApplicationExitEvent += AutoUpdater_ApplicationExitEvent;
				SystemEvents.PowerModeChanged += SystemEvents_PowerModeChanged;
				SystemEvents.SessionSwitch += SystemEvents_SessionSwitch;
				Closing += ScanWindow_Closing;
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception loading the Scan window");
				MessageBox.Show($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
			}
		}

        private bool _closeHandled;
        // Preserves the Sender Name caret across a History-driven text update.
        private int _senderCaret = -1;
        private bool _restoreSenderCaret;
        private async void ScanWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (_closeHandled) return;

            // An async void Closing handler returns at the first await, so the
            // window used to close before the delay and the log were written.
            e.Cancel = true;
            _closeHandled = true;

            StopTimers();
            _viewModel.CancelLifetime();
            PreviewKeyDown -= ScanWindow_PreviewKeyDown;
            AutoUpdater.ApplicationExitEvent -= AutoUpdater_ApplicationExitEvent;
            SystemEvents.PowerModeChanged -= SystemEvents_PowerModeChanged;
            SystemEvents.SessionSwitch -= SystemEvents_SessionSwitch;

            try
            {
                await Task.Delay(1000); // allow the log to flush before exit
                Libmiroppb.Log("Application closing");
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception while closing the Scan window");
            }

            Close();
        }

        private void SystemEvents_PowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
                _ = ResumeAsync();
        }

        private void SystemEvents_SessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon)
                _ = ResumeAsync();
        }

        private async Task ResumeAsync()
        {
            try
            {
                _viewModel.IsOnline = InternetAvailability.IsInternetAvailable();
                // Refresh the short-lived token before the user's next action.
                await _sessionManager.GetValidTokenAsync();
                await _viewModel.ReloadPackagesAndUpdateIfChanged();
                Libmiroppb.Log("Resumed: connection and session refreshed");
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception resuming after sleep/unlock");
            }
        }

        private void StopTimers()
        {
            UpdaterTimer?.Stop();
            OnlineCheckTimer?.Stop();
            SavingOftenTimer?.Stop();
            ReloadingPackagesTimer?.Stop();
        }

        private async void ScanWindow_PreviewKeyDown(object sender, KeyEventArgs e)
		{
			ListViewItem? lvi = Keyboard.FocusedElement as ListViewItem;
			TextBox? tb = Keyboard.FocusedElement as TextBox;
			ScanWindow? sw = Keyboard.FocusedElement as ScanWindow;
			try
			{
				// Focus can be on a Button, ComboBox, menu item, ... not just the
				// elements handled below. Never dereference tb without checking.
				string tbName = tb?.Name ?? string.Empty;
				string tbParent = tb?.Parent?.ToString() ?? string.Empty;

				if (sw == null && lvi == null && !tbName.Contains("Address") && !tbName.Contains("PackageId") && !tbName.Contains("Search") && !tbName.Contains("TxtSenderName") && !tbParent.Contains("DataGridCell"))
				{
					if (e.Key == Key.Enter)
					{
						//lets attempt to save current package before creating new one, if there is a problem with saving, we dont want to lose data by creating new package
						if (_viewModel.SelectedPackage != null)
						{
							if (await _viewModel.RunWithSpinnerResultAsync("Saving...", _viewModel.Save))
							{
								_viewModel.AddNewCommand.Execute(null);
								e.Handled = true;
							}
						}
					}
				}
				else if (tb != null && tbName.Contains("PackageId"))
				{
					if (_viewModel.SelectedPackage != null)
					{
						_viewModel.SelectedPackage.PackageIdValid = !Validation.GetHasError(TxtPackageIdEdit);
						_viewModel.SaveCommand.RaiseCanExecuteChanged();
					}
                    if (e.Key == Key.Enter)
					{
						if (await _viewModel.RunWithSpinnerResultAsync("Saving...", _viewModel.Save))
							MessageBox.Show($"{Loc.Tr("PAS4U.MainWindow.PackageSaved", "Package has been saved manually")}", "");
						else
							MessageBox.Show($"{Loc.Tr("PAS4U.MainWindow.PackageNotSaved", "Error saving package. Please check the package details and try again.")}", "");
						e.Handled = true;
					}
				}
                else if (tb != null && tbName.Contains("TxtSenderName"))
                {
                    if (e.Key == Key.Enter)
                    {
						_viewModel.ShowHistoryCommand.Execute(null);
                        e.Handled = true;
                    }
                }
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception in ScanWindow_PreviewKeyDown");
			}
		}

		DispatcherTimer SavingOftenTimer = new();
		DispatcherTimer ReloadingPackagesTimer = new();
		DispatcherTimer? UpdaterTimer;
		DispatcherTimer? OnlineCheckTimer;

		private void SetupUpdater()
		{
			int minutes = 2;
			Libmiroppb.Log($"Setting up the Updater for every {minutes} minutes");
			UpdaterTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(minutes) };
			UpdaterTimer.Tick += delegate
			{
				Libmiroppb.Log("Checking for update...");
				AutoUpdater.Start(AppSettingsManager.UpdateUrl);
			};
			UpdaterTimer.Start();

			Libmiroppb.Log("Checking for update...");
			AutoUpdater.Start(AppSettingsManager.UpdateUrl); //Checking for update on start
		}

		private async void AutoUpdater_ApplicationExitEvent()
		{
			try
			{
				Libmiroppb.Log("Update starting");
				await Task.Delay(1000); //delay to allow log to write before app closes, otherwise log may not show update starting
				Environment.Exit(0); //Application.Current.Shutdown wasn't working for a customer
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception while exiting for an update");
			}
		}

		private void SetupSavingOften()
		{
			Libmiroppb.Log("Setting up saving every 1 minute");
			SavingOftenTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
			SavingOftenTimer.Tick += delegate
			{
				// Only autosave when there is a modified package and the user is not editing recipient fields
				if (_viewModel.SelectedPackage != null && _viewModel.SelectedPackage.Modified && !_viewModel.IsUserEditingField) //only saving current package
					_ = _viewModel.Save();
			};
			SavingOftenTimer.Start();
		}

        private void SetupReloadingPackages()
        {
            int minutes = 2;
            Libmiroppb.Log($"Setting up refreshing packages every {minutes} minute(s)");
            ReloadingPackagesTimer = new()
            {
                Interval = TimeSpan.FromMinutes(minutes)
            };
            ReloadingPackagesTimer.Tick += async (_, _) =>
            {
                try
                {
                    await _viewModel.ReloadPackagesAndUpdateIfChanged();
                }
                catch (Exception ex)
                {
                    Libmiroppb.Log(ex, "Exception in the package refresh timer");
                }
            };
            ReloadingPackagesTimer.Start();
        }

        private void SetupOnlineCheck()
		{
			int minutes = 1;
			Libmiroppb.Log($"Setting up checking Internet every {minutes} minutes");
			OnlineCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(minutes) };
			OnlineCheckTimer.Tick += delegate
			{
				_viewModel.IsOnline = InternetAvailability.IsInternetAvailable();
			};
			OnlineCheckTimer.Start();
		}

		private void MnuEnglish_Click(object sender, RoutedEventArgs e)
		{
			Loc.Instance.CurrentLanguage = "en";
			AppSettingsManager.SetLanguage("en");
			MnuEnglish.IsChecked = true;
			MnuRussian.IsChecked = false;
		}

		private void MnuRussian_Click(object sender, RoutedEventArgs e)
		{
			Loc.Instance.CurrentLanguage = "ru";
			AppSettingsManager.SetLanguage("ru");
			MnuEnglish.IsChecked = false;
			MnuRussian.IsChecked = true;
		}
	}
}
