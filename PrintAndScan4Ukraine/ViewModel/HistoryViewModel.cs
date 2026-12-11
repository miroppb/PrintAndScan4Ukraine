using PrintAndScan4Ukraine.Command;
using PrintAndScan4Ukraine.Model;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;

namespace PrintAndScan4Ukraine.ViewModel
{
	public class HistoryViewModel : ClosableViewModel
	{
		public DelegateCommand CloseCommand { get; }

		public HistoryViewModel()
		{
			CloseCommand = new DelegateCommand(() => OnClosingRequest(), () => true);
		}

		private bool FilterPreviousShipments(object? obj)
		{
			if (obj is not Package p)
				return false;

			var q = SearchText.Trim();
			if (q.Length == 0)
				return true;

			bool Contains(string? value) => value != null && value.Contains(q, StringComparison.OrdinalIgnoreCase);

			return Contains(p.PackageId)
				|| Contains(p.Sender_Name)
				|| Contains(p.Sender_Address)
				|| Contains(p.Sender_Phone)
				|| Contains(p.Recipient_Name)
				|| Contains(p.Recipient_Address)
				|| Contains(p.Recipient_Phone);
		}

		private string _senderName = string.Empty;

		public string SenderName
		{
			get => _senderName;
			set => SetProperty(ref _senderName, value ?? string.Empty);
		}

		private ObservableCollection<Package> _previousShipments = new();

		// The raw collection
		public ObservableCollection<Package> PreviousShipments
		{
			get => _previousShipments;
			set
			{
				if (!SetProperty(ref _previousShipments, value ?? new ObservableCollection<Package>()))
					return;

				// recreate view when collection is replaced
				PreviousShipmentsView = CollectionViewSource.GetDefaultView(_previousShipments);
				if (PreviousShipmentsView != null)
					PreviousShipmentsView.Filter = FilterPreviousShipments;

				RaisePropertyChanged(nameof(VisibleCount));
				RaisePropertyChanged(nameof(ResultsSummary));
			}
		}

		private ICollectionView? _previousShipmentsView;

		// The view that the UI should bind to (supports filtering)
		public ICollectionView? PreviousShipmentsView
		{
			get => _previousShipmentsView;
			private set => SetProperty(ref _previousShipmentsView, value);
		}

		private string _searchText = string.Empty;

		public string SearchText
		{
			get => _searchText;
			set
			{
				if (!SetProperty(ref _searchText, value ?? string.Empty))
					return;

				PreviousShipmentsView?.Refresh();
				RaisePropertyChanged(nameof(VisibleCount));
				RaisePropertyChanged(nameof(ResultsSummary));
			}
		}

		public int VisibleCount => PreviousShipmentsView?.Cast<object>().Count() ?? 0;

		public string ResultsSummary => PreviousShipments.Count == 0
			? string.Empty
			: string.IsNullOrWhiteSpace(SearchText)
				? $"{PreviousShipments.Count}"
				: $"{VisibleCount} of {PreviousShipments.Count}";

		private Package? _selectedShipment = null;

		public Package? SelectedShipment
		{
			get => _selectedShipment;
			set => SetProperty(ref _selectedShipment, value);
		}
	}
}
