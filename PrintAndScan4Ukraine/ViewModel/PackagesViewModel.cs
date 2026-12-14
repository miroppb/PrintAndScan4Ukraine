using CodingSeb.Localization;
using miroppb;
using PrintAndScan4Ukraine.Command;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Extensions;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;

namespace PrintAndScan4Ukraine.ViewModel
{
	public partial class PackagesViewModel : ClosableViewModel
	{
		private readonly IPackageDataProvider _packageDataProvider;
		private readonly IUserContext _userContext;
		private readonly IDialogService _dialogs;
		private readonly IWindowService _windows;
		private readonly IClock _clock;
		private readonly IFileService _fileService;
		private readonly IUpdateService _updateService;
		private readonly StartupOptions _startupOptions;
		private readonly IPackageIdValidator _idValidator;
		private CancellationTokenSource? _idValidationCts;
		private readonly SemaphoreSlim _saveGate = new(1, 1);

		private string? _lastSyncToken;
		private List<string> barCodes = new();
		public bool WasSomethingSet = false;
		public string BarCodeThatWasSet = string.Empty;

		public event EventHandler? ScrollListBox = null;

		public RangeObservableCollection<Package> Packages { get; } = new();

		// Indicates the user currently has keyboard focus in an editable field
		// (e.g. recipient name/address/phone). Autosave should be suppressed
		// while this is true to avoid disrupting typing.
		public bool IsUserEditingField { get; set; } = false;

		private Visibility _IsSelectedPackageShowing = Visibility.Hidden;

		public Visibility IsSelectedPackageShowing
		{
			get => _IsSelectedPackageShowing;
			set
			{
				_IsSelectedPackageShowing = value;
				RaisePropertyChanged();
			}
		}

		public PackagesViewModel(
			IPackageDataProvider packageDataProvider,
			IUserContext userContext,
			IDialogService dialogs,
			IWindowService windows,
			IClock clock,
			IFileService fileService,
			IUpdateService updateService,
			StartupOptions startupOptions,
			IPackageIdValidator idValidator)
		{
			_packageDataProvider = packageDataProvider;
			_userContext = userContext;
			_dialogs = dialogs;
			_windows = windows;
			_clock = clock;
			_fileService = fileService;
			_updateService = updateService;
			_startupOptions = startupOptions;
			_idValidator = idValidator;

			SaveCommand = new AsyncDelegateCommand(ExecuteSaveAsync, () => CanSave, ex => OnCommandError(ex, nameof(SaveCommand)));
			ShowHistoryCommand = new AsyncDelegateCommand(ShowHistoryAsync, () => CanShowHistory, ex => OnCommandError(ex, nameof(ShowHistoryCommand)));
			SaveAllCommand = new AsyncDelegateCommand(SaveAllAsync, null, ex => OnCommandError(ex, nameof(SaveAllCommand)));
			ShipCommand = new AsyncDelegateCommand(ShowShipWindowAsync, () => CanShip, ex => OnCommandError(ex, nameof(ShipCommand)));
			AddNewCommand = new AsyncDelegateCommand(ShowAddNewWindowAsync, () => CanAddNew, ex => OnCommandError(ex, nameof(AddNewCommand)));
			AddMultipleCommand = new DelegateCommand(ExecuteAddMultiple, () => CanAddNew);
			ArriveCommand = new AsyncDelegateCommand(ShowArriveWindowAsync, () => CanArrive, ex => OnCommandError(ex, nameof(ArriveCommand)));
			DeliverCommand = new AsyncDelegateCommand(ShowDeliverWindowAsync, () => CanDeliver, ex => OnCommandError(ex, nameof(DeliverCommand)));
			ExportCommand = new DelegateCommand(ExecuteExport);
			DoneCommand = new AsyncDelegateCommand(ExecuteDoneAsync, null, ex => OnCommandError(ex, nameof(DoneCommand)));
			GenerateReportCommand = new AsyncDelegateCommand(ExecuteGenerateReportAsync, null, ex => OnCommandError(ex, nameof(GenerateReportCommand)));
			RadioDateChecked = new DelegateCommand(ExecuteRadioDateChecked);
			RadioStatusChecked = new DelegateCommand(ExecuteRadioStatusChecked);
			EditPackageIDCommand = new DelegateCommand(ExecuteEditPackageID, () => CanEditPackageID);
			ShowSearchCommand = new DelegateCommand(ExecuteShowSearch, () => AccessToSeePackages && AccessToSeeSender);
			ShowCheckUpdateCommand = new DelegateCommand(ExecuteCheckUpdate, () => IsOnline);
			ShowFindRepeatingRecipientsCommand = new DelegateCommand(ExecuteShowFindRepeatingRecipients, () => AccessToSeePackages);
			ClearSearchCommand = new DelegateCommand(ExecuteClearSearch);
			ShowEditPreviousShipmentCommand = new DelegateCommand(ExecuteShowEditPreviousShipment, () => AccessToSeePackages & CanShip);
			CompletePreviousCommand = new AsyncDelegateCommand(ExecuteCompletePreviousAsync, () => EditingPreviousShipment, ex => OnCommandError(ex, nameof(CompletePreviousCommand)));
			ShowVerifyPackagesCommand = new DelegateCommand(ExecuteShowVerifyPackages, () => AccessToSeePackages & CanAddNew);
			RedownloadUpdateCommand = new DelegateCommand(ExecuteRedownloadUpdate, () => ShowRedownloadUpdate);

			_userContext.Changed += (_, _) =>
			{
				RaisePropertyChanged(nameof(CurrentUser));
				RaisePropertyChanged(nameof(AccessToEditSender));
				RaisePropertyChanged(nameof(AccessToEditReceipient));
				SaveCommand.RaiseCanExecuteChanged();
				ShipCommand.RaiseCanExecuteChanged();
				AddNewCommand.RaiseCanExecuteChanged();
				ArriveCommand.RaiseCanExecuteChanged();
				DeliverCommand.RaiseCanExecuteChanged();
			};

			_ = CheckSystemTimeAsync();
		}

		private async Task ValidatePackageIdAsync(Package package)
		{
			// Debounce: NewPackageId changes on every keystroke. Only the last
			// value should reach the server.
			try { _idValidationCts?.Cancel(); } catch (ObjectDisposedException) { }
			var cts = new CancellationTokenSource();
			_idValidationCts = cts;

			try
			{
				await Task.Delay(300, cts.Token).ConfigureAwait(true);

				package.ClearError(nameof(Package.NewPackageId));

				string id = (package.NewPackageId ?? string.Empty).Trim().ToLowerInvariant();
				if (string.IsNullOrWhiteSpace(id))
				{
					package.SetError(nameof(Package.NewPackageId), "Package ID cannot be empty.");
					return;
				}

				if (string.Equals(id, package.OriginalPackageId.Trim().ToLowerInvariant(), StringComparison.OrdinalIgnoreCase))
					return;

				if (!APIPackageDataProvider.IsValidPackageId(id))
				{
					package.SetError(nameof(Package.NewPackageId), Loc.Tr("PAS4U.MainWindow.WrongPackageIdFormat", "Package ID must look like CV123456789US."));
					return;
				}

				bool exists = await _idValidator.ExistsAsync(id, cts.Token).ConfigureAwait(true);
				if (cts.IsCancellationRequested)
					return;

				if (exists)
					package.SetError(nameof(Package.NewPackageId), "ID already exists.");
			}
			catch (OperationCanceledException)
			{
				// A newer keystroke superseded this validation.
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception validating new package ID");
			}
			finally
			{
				if (ReferenceEquals(_idValidationCts, cts))
					_idValidationCts = null;
				cts.Dispose();
			}
		}

		private void OnCommandError(Exception ex, string context)
		{
			Libmiroppb.Log(ex, $"Exception in {context}");
			DoneButtonEnabled = true;
			SpinnerVisible = Visibility.Collapsed;
			_dialogs.ShowError(Loc.Tr("PAS4U.SearchSelectionWindow.Error", "An unexpected error occused. Please try again."));
		}

		private async Task CheckSystemTimeAsync()
		{
			try
			{
				DateTimeOffset serverUtc = await _packageDataProvider.GetServerDateUtc(LifetimeToken).ConfigureAwait(true);
				TimeSpan diff = (_clock.UtcNowOffset - serverUtc).Duration();
				if (diff.TotalHours > 1)
				{
					Libmiroppb.Log("System time out of sync");
					_dialogs.ShowMessage(Loc.Tr("PAS4U.MainWindow.SystemTimeOutOfSync", "We detected that the current system time is out of sync. Please fix or run this application as Administrator"));
				}
			}
			catch (OperationCanceledException)
			{
				// The window is closing.
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception in CheckSystemTime");
			}
		}

		private Package? _selectedPackage;
		public Package SelectedPackage
		{
			get => _selectedPackage!;
			set
			{
                if (_selectedPackage != null)
                {
                    _selectedPackage.ErrorsChanged -= SelectedPackage_ErrorsChanged;
                    _selectedPackage.PropertyChanged -= SelectedPackage_PropertyChanged;
                    _idValidationCts?.Cancel();

                    if (_selectedPackage.Modified)
                        _ = SavePreviousPackageAsync(_selectedPackage); // Save previous package
                }

                _selectedPackage = value;

                if (_selectedPackage != null)
                {
                    // Edits are tracked only for packages the user has opened, so
                    // loading the list from the API/cache never marks everything dirty.
                    _selectedPackage.TrackChanges = true;
                    _selectedPackage.ErrorsChanged += SelectedPackage_ErrorsChanged;
                    _selectedPackage.PropertyChanged += SelectedPackage_PropertyChanged;
                }

                RaisePropertyChanged();
				if (_selectedPackage != null)
				{
					IsSelectedPackageShowing = Visibility.Visible;
					_ = GetPackageLastStatusSafe();
					SelectedPackage.NewPackageId = SelectedPackage.PackageId.ToLower();
					ScrollListBox?.Invoke(this, EventArgs.Empty);
				}
				else
					IsSelectedPackageShowing = Visibility.Hidden;

				SaveCommand.RaiseCanExecuteChanged();
				ShowHistoryCommand.RaiseCanExecuteChanged();
			}
		}

        private void SelectedPackage_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            SaveCommand.RaiseCanExecuteChanged();

            if (e.PropertyName == nameof(Package.NewPackageId) &&
                sender is Package package &&
                package.IsPackageBeingEdited)
            {
                _ = ValidatePackageIdAsync(package);
            }
        }

        private void SelectedPackage_ErrorsChanged(object? sender, DataErrorsChangedEventArgs e)
        {
            SaveCommand.RaiseCanExecuteChanged();
        }

        private async Task SavePreviousPackageAsync(Package package)
        {
            try
            {
                await Save(package, -1).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception saving package on selection change");
            }
        }

        private async Task GetPackageLastStatusSafe()
        {
            try
            {
                await GetPackageLastStatus().ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // The window is closing.
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception loading last package status");
            }
        }

        private async Task GetPackageLastStatus()
		{
			var package = _selectedPackage;
			if (package == null) return;

			var statuses = await _packageDataProvider.GetStatusByPackage(package.PackageId, LifetimeToken).ConfigureAwait(true);

			// The user may have selected another package while the request was in
			// flight; never show the previous package's status on the new selection.
			if (!ReferenceEquals(_selectedPackage, package)) return;

			SelectedPackageLastStatus = statuses?.LastOrDefault();
		}

		private Package_Status? _SelectedPackageStatus = new();

		public Package_Status? SelectedPackageLastStatus
		{
			get => _SelectedPackageStatus;
			set
			{
				_SelectedPackageStatus = value;
				RaisePropertyChanged();
			}
		}

		public Users CurrentUser
		{
			get => _userContext.Current;
			set => _userContext.Set(value);
		}

		private bool _isOnline = true;

		public bool IsOnline
		{
			get => _isOnline;
			set
			{
				_isOnline = value;
				RaisePropertyChanged();
			}
		}

		private string _barCode = string.Empty;

		public string BarCode
		{
			get => _barCode;
			set
			{
				_barCode = value;
				RaisePropertyChanged();
			}
		}

		private string _lastSaved = string.Empty;

		public string LastSaved
		{
			get => _lastSaved;
			set
			{
				_lastSaved = value;
				RaisePropertyChanged();
			}
		}

		private string _CodesScanned = $"{Loc.Tr("PAS4U.ScanShippedWindow.BarcodesScanned", "Barcodes Scanned")}: 0";

		public string CodesScanned
		{
			get => _CodesScanned;
			set
			{
				_CodesScanned = value;
				RaisePropertyChanged();
			}
		}


		private DateTime _ExportStartDate = DateTime.Now.AddDays(-1);

		public DateTime ExportStartDate
		{
			get => _ExportStartDate;
			set
			{
				_ExportStartDate = value;
				RaisePropertyChanged();
			}
		}


		private DateTime _ExportEndDate = DateTime.Now;

		public DateTime ExportEndDate
		{
			get => _ExportEndDate;
			set
			{
				_ExportEndDate = value;
				RaisePropertyChanged();
			}
		}

		private Visibility _SpinnerVisible = Visibility.Collapsed;

		public Visibility SpinnerVisible
		{
			get => _SpinnerVisible;
			set
			{
				_SpinnerVisible = value;
				RaisePropertyChanged();
			}
		}

		private string _loadingText = string.Empty;

		public string LoadingText
		{
			get => _loadingText;
			set
			{
				_loadingText = value;
				RaisePropertyChanged();
			}
		}

		// Nested/overlapping user actions share one overlay. The counter keeps
		// the first operation from hiding it while a later one is still running.
		private int _spinnerDepth;

		private void ShowSpinner(string text)
		{
			_spinnerDepth++;
			LoadingText = text;
			SpinnerVisible = Visibility.Visible;
		}

		private void HideSpinner()
		{
			if (--_spinnerDepth > 0)
				return;

			_spinnerDepth = 0;
			SpinnerVisible = Visibility.Collapsed;
			LoadingText = string.Empty;
		}

		/// <summary>
		/// Shows the blocking overlay while a user-initiated operation runs.
		/// Background work (autosave, package refresh) must call the plain
		/// methods instead, so it never steals input.
		/// </summary>
		public async Task RunWithSpinnerAsync(string text, Func<Task> operation)
		{
			ShowSpinner(text);
			try
			{
				await operation().ConfigureAwait(true);
			}
			finally
			{
				HideSpinner();
			}
		}

		public async Task<T> RunWithSpinnerResultAsync<T>(string text, Func<Task<T>> operation)
		{
			ShowSpinner(text);
			try
			{
				return await operation().ConfigureAwait(true);
			}
			finally
			{
				HideSpinner();
			}
		}

		private bool _ExportButtonEnabled = false;

		public bool ExportButtonEnabled
		{
			get => _ExportButtonEnabled;
			set
			{
				_ExportButtonEnabled = value;
				RaisePropertyChanged();
			}
		}

		public bool ReportAll { get; set; } = false;

		public int ReportLastStatus { get; set; } = 2;

		private bool _AddMultipleNew = false;

		public bool AddMultipleNew
		{
			get => _AddMultipleNew;
			set
			{
				_AddMultipleNew = value;
				RaisePropertyChanged();
			}
		}

		private string _AddMultipleButton = $"{Loc.Tr("PAS4U.ScanNewWindow.Multiple", "Add Multiple")}";

		public string AddMultipleButton
		{
			get => _AddMultipleButton;
			set
			{
				_AddMultipleButton = value;
				RaisePropertyChanged();
			}
		}

		private string _AddMultipleText = $"{Loc.Tr("PAS4U.ScanNewWindow.TopText", "Scan New Barcode to Add")}";

		public string AddMultipleText
		{
			get => _AddMultipleText;
			set
			{
				_AddMultipleText = value;
				RaisePropertyChanged();
			}
		}

		private Visibility _AddMultipleVisible = Visibility.Visible;

		public Visibility AddMultipleVisible
		{
			get => _AddMultipleVisible;
			set
			{
				_AddMultipleVisible = value;
				RaisePropertyChanged();
			}
		}

		private bool _IsEditingPackageID = false;

		public bool IsEditingPackageID
		{
			get => _IsEditingPackageID;
			set
			{
				_IsEditingPackageID = value;
				RaisePropertyChanged();
			}
		}

		private bool _DoneButtonEnabled = true;

		public bool DoneButtonEnabled
		{
			get => _DoneButtonEnabled;
			set
			{
				_DoneButtonEnabled = value;
				RaisePropertyChanged();
			}
		}

#if DEBUG
		public static string Header => "Scan Packages v. " + Assembly.GetExecutingAssembly().GetName().Version!.ToString() + " -Debug";
#else
		public string Header => "Scan Packages v. " + Assembly.GetExecutingAssembly().GetName().Version!.ToString();
#endif

		private static char ToChar(Key key)
		{
			char c = '\0';
			if ((key >= Key.A) && (key <= Key.Z))
			{
				c = (char)('a' + (key - Key.A)); //Ignore letters
			}

			else if ((key >= Key.D0) && (key <= Key.D9))
			{
				c = (char)('0' + (key - Key.D0));
			}

			return c;
		}

        private ICollectionView? _filteredView;
        private string _searchQuery = string.Empty;

        public ICollectionView FilteredPackages
        {
            get
            {
                if (_filteredView == null)
                {
                    _filteredView = CollectionViewSource.GetDefaultView(Packages);
                    _filteredView.Filter = o => FilterPackage(o as Package);
                }
                return _filteredView;
            }
        }

        public string SearchQuery
        {
            get => _searchQuery;
            set
            {
                if (_searchQuery == value) return;
                _searchQuery = value ?? string.Empty;
                RaisePropertyChanged();
                // Only refresh the view. Do not auto-select the first hit: a
                // selection change would save the previous package and fetch its
                // statuses on every keystroke, which caused lag/caret jumps.
                _filteredView?.Refresh();
            }
        }

        private bool FilterPackage(Package? p)
        {
            if (p == null) return false;
            if (string.IsNullOrWhiteSpace(SearchQuery)) return true;
            try
            {
                return p.PackageId != null && p.PackageId.IndexOf(SearchQuery, StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return true;
            }
        }

		public bool EditingPreviousShipment { get; set; } = false;
    }
}
