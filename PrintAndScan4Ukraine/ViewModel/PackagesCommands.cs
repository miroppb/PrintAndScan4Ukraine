using PrintAndScan4Ukraine.Command;

namespace PrintAndScan4Ukraine.ViewModel
{
	public partial class PackagesViewModel
	{
		public AsyncDelegateCommand SaveCommand { get; }
		public AsyncDelegateCommand ShowHistoryCommand { get; }
		public AsyncDelegateCommand SaveAllCommand { get; }
		public AsyncDelegateCommand ShipCommand { get; }
		public AsyncDelegateCommand AddNewCommand { get; }
		public DelegateCommand AddMultipleCommand { get; }
		public AsyncDelegateCommand ArriveCommand { get; }
		public AsyncDelegateCommand DeliverCommand { get; }
		public DelegateCommand ExportCommand { get; }
		public AsyncDelegateCommand DoneCommand { get; }
		public AsyncDelegateCommand GenerateReportCommand { get; }
		public DelegateCommand RadioDateChecked {  get; }
		public DelegateCommand RadioStatusChecked { get; }
		public DelegateCommand EditPackageIDCommand { get; }
		public DelegateCommand ShowSearchCommand { get; }
		public DelegateCommand ShowCheckUpdateCommand { get; }
		public DelegateCommand ShowFindRepeatingRecipientsCommand { get; }
		public DelegateCommand ClearSearchCommand { get; set; }
		public DelegateCommand ShowEditPreviousShipmentCommand { get; }
		public AsyncDelegateCommand CompletePreviousCommand { get; }
		public DelegateCommand ShowVerifyPackagesCommand { get; }
		public DelegateCommand RedownloadUpdateCommand { get; }

	}
}
