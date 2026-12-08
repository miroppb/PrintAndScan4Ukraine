using CodingSeb.Localization;
using miroppb;
using PrintAndScan4Ukraine.Command;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Model;
using ServiceStack;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;

namespace PrintAndScan4Ukraine.ViewModel
{
	public class SearchViewModel : ClosableViewModel, INotifyPropertyChanged
	{
		public event PropertyChangedEventHandler? PropertyChanged;

		protected virtual void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
		{
			PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
		}

		public List<string> PackagesOnList = [];

		public DelegateCommand SearchCommand { get; }
		public DelegateCommand RadioSearchCheckedCommand { get; }
		public DelegateCommand CloseCommand { get; }

		public SearchViewModel()
		{
			SearchCommand = new DelegateCommand(ExecuteSearchCommand, () => !IsSearching);
			RadioSearchCheckedCommand = new DelegateCommand(ExecuteRadioSearchCheckedCommand, () => true);
			CloseCommand = new DelegateCommand(ExecuteCloseCommand, () => true);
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

		private async void ExecuteSearchCommand()
		{
			// The button is also disabled while searching, but this guard makes
			// sure a fast double click can never start two searches at once.
			if (IsSearching)
				return;

			string query = (SearchParam ?? string.Empty).Trim();
			if (query.Length == 0)
			{
				MessageBox.Show(Loc.Tr("PAS4U.SearchSelectionWindow.EmptySearch", "Please enter something to search for."));
				return;
			}

			IsSearching = true;

			try
			{
				bool openResults = false;
				bool packageSearch = WhatAreWeSearchingFor == SearchFor.PackageID;
				string searchValue = packageSearch ? NormalizePackageId(query) : query;

				// Show the user the full package ID that was actually searched for.
				if (packageSearch && searchValue != SearchParam)
					SearchParam = searchValue;

				//search for item(s) with DataProvider
				IPackageDataProvider _provider = new APIPackageDataProvider(new ApiService(Secrets.ApiKey));
				PreviousShipments.Clear();
				SelectedShipment = null;

				if (packageSearch)
				{
					Libmiroppb.Log($"Searching for Package: {searchValue}");
					TopText = string.Format(Loc.Tr("PAS4U.SearchWindow.TopTextPackage", "Search Results for Package: {0}"), searchValue);

					var temp_packages = await _provider.GetPackageAsync(searchValue, ArchiveChecked);
					var statuses = await _provider.GetStatusByPackage(searchValue);

					if (temp_packages != null && temp_packages.Any())
					{
						// Mapping can be slow for big result sets; keep the UI (and the spinner) responsive.
						var mapped = await Task.Run(() => _provider.MapPackagesAndStatusesToLess(temp_packages, statuses ?? []));
						PreviousShipments.AddDistinctRange(mapped);
						openResults = PreviousShipments.Count > 0;
					}
					else if (statuses != null && statuses.Any()) //no package but statuses exist
					{
						List<Package_Status> s = statuses.Where(s => s.PackageId == searchValue).ToList();
						List<string> so = new();
						s.ForEach(x => so.Add(x.ToString()));
						string status_string = so.Join(Environment.NewLine);

						MessageBox.Show(string.Format(Loc.Tr("PAS4U.SearchSelectionWindow.NoIDButStatus", "{0} isn't in the database, but there statuses:{1}"),
							searchValue, $"{Environment.NewLine}{Environment.NewLine}{status_string}"));
					}
					else
					{
						MessageBox.Show(string.Format(Loc.Tr("PAS4U.SearchSelectionWindow.NoResults", "No packages found for {0}."), searchValue));
					}
				}
				else
				{
					Libmiroppb.Log($"Searching by Sender: {searchValue}");
					TopText = string.Format(Loc.Tr("PAS4U.SearchWindow.TopTextSender", "Search Results for Sender: {0}"), searchValue);

					var temp_packages = await _provider.GetByNameAsync(searchValue, false, ArchiveChecked);
					if (temp_packages != null && temp_packages.Any())
					{
						var statuses = await _provider.GetAllStatuses(temp_packages.Select(x => x.PackageId).ToList(), ArchiveChecked);
						if (statuses != null)
						{
							var mapped = await Task.Run(() => _provider.MapPackagesAndStatusesToLess(temp_packages, statuses));
							PreviousShipments.AddDistinctRange(mapped);
							openResults = PreviousShipments.Count > 0;
						}
						else
							MessageBox.Show($"{Loc.Tr("PAS4U.SearchSelectionWindow.Error", "An unexpected error occused. Please try again.")}");
					}
					else
					{
						MessageBox.Show(string.Format(Loc.Tr("PAS4U.SearchSelectionWindow.NoPackages", "{0} has no packages in the database"), searchValue));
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
					SearchWindow searchWindow = new(this);
					searchWindow.ShowDialog();
				}
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception in ExecuteSearchCommand");
				MessageBox.Show($"{Loc.Tr("PAS4U.SearchSelectionWindow.Error", "An unexpected error occused. Please try again.")}");
			}
			finally
			{
				IsSearching = false;
			}
		}

		public void ExecuteCloseCommand()
		{
			OnClosingRequest();
		}

		private ObservableCollection<Package_less> _previousShipments = new();

		public ObservableCollection<Package_less> PreviousShipments
		{
			get => _previousShipments;
			set
			{
				_previousShipments = value;
				RaisePropertyChanged();
			}
		}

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
