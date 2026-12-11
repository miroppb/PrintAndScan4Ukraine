using miroppb;
using PrintAndScan4Ukraine.Command;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Printing;
using System.Collections.ObjectModel;
using System.Threading.Tasks;

namespace PrintAndScan4Ukraine.ViewModel
{
	public partial class PrintViewModel : ClosableViewModel
	{
		private readonly IPrintDataProvider _dataProvider;

		public string Error => string.Empty;

		//public string this[string columnName]
		//{
		//	get
		//	{
		//		if (columnName == nameof(Starting) || columnName == nameof(Ending))
		//		{
		//			if (Starting < 100000000 || Starting > 999999999 || Ending < 100000000 || Ending > 999999999)
		//			{
		//				CanPrint = false;
		//				return "7 digits please";
		//			}
		//			else if (_dataProvider.FindPackagesBetweenRange(Starting, Ending))
		//			{
		//				CanPrint = false;
		//				return "Packages within these ranges already exist.";
		//			}
		//		}
		//		CanPrint = true;
		//		return string.Empty;
		//	}
		//}

		public PrintViewModel(IPrintDataProvider dataProvider)
		{
			_dataProvider = dataProvider;
			PrintCommand = new AsyncDelegateCommand(Print, () => CanPrint);
			CancelCommand = new DelegateCommand(CancelPrinting, () => CanCancel);
		}

		public ObservableCollection<string> Printers { get; } = new();
		private string _selectedPrinter = string.Empty;

		public string SelectedPrinter
		{
			get => _selectedPrinter;
			set
			{
				_selectedPrinter = value;
				RaisePropertyChanged();
			}
		}


		private int _starting = 300000001;
		public int Starting
		{
			get => _starting;
			set
			{
				_starting = value;
				RaisePropertyChanged();
				_ = ValidateRangeAsync();
			}
		}

		private int _ending = 300000002;
		public int Ending
		{
			get => _ending;
			set
			{
				_ending = value;
				RaisePropertyChanged();
                _ = ValidateRangeAsync();
            }
		}

		private int _copies = 1;
		public int Copies
		{
			get => _copies;
			set
			{
				_copies = value;
				RaisePropertyChanged();
			}
		}

		public AsyncDelegateCommand PrintCommand { get; }
		public DelegateCommand CancelCommand { get; }

		private bool _canPrint = true;
		public bool CanPrint
		{
			get => _canPrint;
			set
			{
				_canPrint = value;
				PrintCommand.RaiseCanExecuteChanged();
			}
		}

		private bool _canCancel = true;
		public bool CanCancel
		{
			get => _canCancel;
			set
			{
				_canCancel = value;
				CancelCommand.RaiseCanExecuteChanged();
			}
		}

		private async Task Print()
		{
			CanPrint = false;
			Libmiroppb.Log($"Printing from {Starting} to {Ending}, {Copies} copies, to printer {SelectedPrinter}");
			await _dataProvider.PrintBarcodes(Starting, Ending, Copies, SelectedPrinter, LifetimeToken);
			CanPrint = true;
		}

		private void CancelPrinting()
		{
			Libmiroppb.Log("Trying to cancel any print jobs...");
			_dataProvider.CancelPrinting(SelectedPrinter);
		}

		public void LoadPrinters()
		{
			foreach (string a in _dataProvider.LoadPrinters())
				Printers.Add(a);
		}
	}
}
