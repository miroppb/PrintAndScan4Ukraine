using CodingSeb.Localization;
using miroppb;
using PrintAndScan4Ukraine.Command;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.Services;
using ServiceStack;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;

namespace PrintAndScan4Ukraine.ViewModel
{
	public class SearchViewModel : ClosableViewModel
	{
		public List<string> PackagesOnList = [];

		/// <summary>
		/// Set by the results window when the user opens a package. Read by the
		/// window service after the modal window closes.
		/// </summary>
		public string? SelectedPackageId { get; set; }

		private readonly IPackageDataProvider _provider;
		private readonly IDialogService _dialogs;
		private readonly IWindowService _windows;
		private CancellationTokenSource? _searchCts;

		public AsyncDelegateCommand SearchCommand { get; }
		public DelegateCommand RadioSearchCheckedCommand { get; }
		public DelegateCommand CloseCommand { get; }

		public SearchViewModel(IPackageDataProvider provider, IDialogService dialogs, IWindowService windows)
		{
			_provider = provider;
			_dialogs = dialogs;
			_windows = windows;
			SearchCommand = new AsyncDelegateCommand(ExecuteSearchAsync, () => !IsSearching, OnSearchError);
			RadioSearchCheckedCommand = new DelegateCommand(ExecuteRadioSearchCheckedCommand, () => true);
			CloseCommand = new DelegateCommand(ExecuteCloseCommand, () => true);
		}

		private void OnSearchError(Exception ex)
		{
			Libmiroppb.Log(ex, "Exception in ExecuteSearchCommand");
			_dialogs.ShowError(Loc.Tr("PAS4U.SearchSelectionWindow.Error", "An unexpected error occused. Please try again."));
		}

		/// <summary>
		/// Turns a bare package number into a full package ID.
		/// "123456789" -> "cv123456789us" and "cv123456789" -> "cv123456789us".
		/// Anything else is returned trimmed, with whitespace removed.
		/// </summary>
		public static string NormalizePackageId(string? input)
		{
			if (string.IsNullOrWhiteSpace(input))
				return string.Empty;

			string value = new string(input.Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();

			if (value.All(char.IsDigit))
				return $"cv{value}us";

			if (value.StartsWith("cv") && value.Length > 2 && value[2..].All(char.IsDigit))
				return $"{value}us";

			return value;
		}

		private void ExecuteRadioSearchCheckedCommand(object obj)
		{
			if (obj as string == "Package")
				WhatAreWeSearchingFor = SearchFor.PackageID;
			else
				WhatAreWeSearchingFor = SearchFor.Name;
		}

		private async Task ExecuteSearchAsync()
		{
			// The button is also disabled while searching, but this guard makes
			// sure a fast double click can never start two searches at once.
			if (IsSearching)
				return;

			string query = (SearchParam ?? string.Empty).Trim();
			if (query.Length == 0)
			{
				_dialogs.ShowMessage(Loc.Tr("PAS4U.SearchSelectionWindow.EmptySearch", "Please enter something to search for."));
				return;
			}

			IsSearching = true;

			try { _searchCts?.Cancel(); } catch (ObjectDisposedException) { }
			var cts = CancellationTokenSource.CreateLinkedTokenSource(LifetimeToken);
			_searchCts = cts;
			var token = cts.Token;
			var stopwatch = System.Diagnostics.Stopwatch.StartNew();

			// A new search replaces the results, so drop any filter from the old ones.
			SearchText = string.Empty;

			try
			{
				bool openResults = false;
				bool packageSearch = WhatAreWeSearchingFor == SearchFor.PackageID;
				string searchValue = packageSearch ? NormalizePackageId(query) : query;

				// Show the user the full package ID that was actually searched for.
				if (packageSearch && searchValue != SearchParam)
					SearchParam = searchValue;

				//search for item(s) with DataProvider
				PreviousShipments.Clear();
				SelectedShipment = null;

				if (packageSearch)
				{
					Libmiroppb.Log($"Searching for Package: {searchValue}");
					TopText = string.Format(Loc.Tr("PAS4U.SearchWindow.TopTextPackage", "Search Results for Package: {0}"), searchValue);

					var temp_packages = await _provider.GetPackageAsync(searchValue, ArchiveChecked, token);
					var statuses = await _provider.GetStatusByPackage(searchValue, token);

					if (temp_packages != null && temp_packages.Any())
					{
						// Mapping can be slow for big result sets; keep the UI (and the spinner) responsive.
						var mapped = await Task.Run(() => _provider.MapPackagesAndStatusesToLess(temp_packages, statuses ?? []), token);
						PreviousShipments.AddDistinctRange(mapped);
						openResults = PreviousShipments.Count > 0;
					}
					else if (statuses != null && statuses.Any()) //no package but statuses exist
					{
						List<Package_Status> s = statuses.Where(s => s.PackageId == searchValue).ToList();
						List<string> so = new();
						s.ForEach(x => so.Add(x.ToString()));
						string status_string = so.Join(Environment.NewLine);

						_dialogs.ShowMessage(string.Format(Loc.Tr("PAS4U.SearchSelectionWindow.NoIDButStatus", "{0} isn't in the database, but there statuses:{1}"),
							searchValue, $"{Environment.NewLine}{Environment.NewLine}{status_string}"));
					}
					else
					{
						_dialogs.ShowMessage(string.Format(Loc.Tr("PAS4U.SearchSelectionWindow.NoResults", "No packages found for {0}."), searchValue));
					}
				}
				else
				{
					Libmiroppb.Log($"Searching by Sender: {searchValue}");
					TopText = string.Format(Loc.Tr("PAS4U.SearchWindow.TopTextSender", "Search Results for Sender: {0}"), searchValue);

					var temp_packages = await _provider.GetByNameAsync(searchValue, false, ArchiveChecked, false, null, token);
					if (temp_packages != null && temp_packages.Any())
					{
						var statuses = await _provider.GetAllStatuses(temp_packages.Select(x => x.PackageId).ToList(), ArchiveChecked, token);
						if (statuses != null)
						{
							var mapped = await Task.Run(() => _provider.MapPackagesAndStatusesToLess(temp_packages, statuses), token);
							PreviousShipments.AddDistinctRange(mapped);
							openResults = PreviousShipments.Count > 0;
						}
						else
							_dialogs.ShowError($"{Loc.Tr("PAS4U.SearchSelectionWindow.Error", "An unexpected error occused. Please try again.")}");
					}
					else
					{
						_dialogs.ShowMessage(string.Format(Loc.Tr("PAS4U.SearchSelectionWindow.NoPackages", "{0} has no packages in the database"), searchValue));
					}
				}

				if (openResults)
				{
					ResultsSummary = PreviousShipments.Count == 1
						? Loc.Tr("PAS4U.SearchWindow.OneResult", "1 result")
						: string.Format(Loc.Tr("PAS4U.SearchWindow.Results", "{0} results"), PreviousShipments.Count);

					Libmiroppb.Log($"Results found: {string.Join(", ", PreviousShipments.Select(x => x.PackageId))}");

					// Hide the loader before the modal results window opens.
					IsSearching = false;

					//open Search Window with options
					_windows.ShowSearchResults(this);
				}
			}
			finally
			{
				if (ReferenceEquals(_searchCts, cts))
					_searchCts = null;
				cts.Dispose();
				IsSearching = false;
				stopwatch.Stop();
				Libmiroppb.Log($"Search finished: {PreviousShipments.Count} result(s) in {stopwatch.ElapsedMilliseconds} ms");
			}
		}

		public void ExecuteCloseCommand()
		{
			try { _searchCts?.Cancel(); } catch (ObjectDisposedException) { }
			OnClosingRequest();
		}

		private ObservableCollection<Package_less> _previousShipments = new();

		public ObservableCollection<Package_less> PreviousShipments
		{
			get => _previousShipments;
			set
			{
				_previousShipments = value ?? new ObservableCollection<Package_less>();
				_filteredShipments = null;
				RaisePropertyChanged();
				RaisePropertyChanged(nameof(FilteredShipments));
				RaisePropertyChanged(nameof(VisibleResultsSummary));
			}
		}

		private string _searchText = string.Empty;

		/// <summary>Free-text filter applied to the current results.</summary>
		public string SearchText
		{
			get => _searchText;
			set
			{
				if (_searchText == value) return;
				_searchText = value ?? string.Empty;
				RaisePropertyChanged();
				_filteredShipments?.Refresh();
				RaisePropertyChanged(nameof(VisibleResultsSummary));
			}
		}

		private ICollectionView? _filteredShipments;

		public ICollectionView FilteredShipments
		{
			get
			{
				if (_filteredShipments == null)
				{
					_filteredShipments = CollectionViewSource.GetDefaultView(PreviousShipments);
					_filteredShipments.Filter = FilterShipment;
				}
				return _filteredShipments;
			}
		}

		private bool FilterShipment(object? obj)
		{
			if (obj is not Package_less p) return false;

			var q = SearchText.Trim();
			if (q.Length == 0) return true;

			bool Contains(string? value) => value != null && value.Contains(q, StringComparison.OrdinalIgnoreCase);

			return Contains(p.PackageId)
				|| Contains(p.Sender_Name)
				|| Contains(p.Sender_Address)
				|| Contains(p.Sender_Phone)
				|| Contains(p.Recipient_Name)
				|| Contains(p.Recipient_Address)
				|| Contains(p.Recipient_Phone)
				|| Contains(p.Statuses);
		}

		public string VisibleResultsSummary => SearchText.Trim().Length == 0
			? string.Empty
			: $"{FilteredShipments.Cast<object>().Count()} of {PreviousShipments.Count}";

		private Package_less? _SelectedShipment = null;

		public Package_less? SelectedShipment
		{
			get => _SelectedShipment;
			set
			{
				_SelectedShipment = value;
				RaisePropertyChanged();
			}
		}

		private string _SearchParam = string.Empty;

		public string SearchParam
		{
			get => _SearchParam;
			set
			{
				_SearchParam = value ?? string.Empty;
				RaisePropertyChanged();
			}
		}

		private SearchFor _WhatAreWeSearchingFor = 0;

		public SearchFor WhatAreWeSearchingFor
		{
			get => _WhatAreWeSearchingFor;
			set
			{
				_WhatAreWeSearchingFor = value;
				RaisePropertyChanged();
			}
		}

		public enum SearchFor
		{
			PackageID,
			Name
		}

		private string _TopText = string.Empty;

		public string TopText
		{
			get => _TopText;
			set
			{
				_TopText = value;
				RaisePropertyChanged();
			}
		}

		private string _ResultsSummary = string.Empty;

		public string ResultsSummary
		{
			get => _ResultsSummary;
			set
			{
				_ResultsSummary = value;
				RaisePropertyChanged();
			}
		}

		private bool _ArchiveChecked = false;

		public bool ArchiveChecked
		{
			get => _ArchiveChecked;
			set
			{
				_ArchiveChecked = value;
				RaisePropertyChanged();
			}
		}

		private bool _IsSearching = false;

		public bool IsSearching
		{
			get => _IsSearching;
			set
			{
				if (_IsSearching == value)
					return;

				_IsSearching = value;
				RaisePropertyChanged();
				SearchCommand.RaiseCanExecuteChanged();
			}
		}
	}
}
