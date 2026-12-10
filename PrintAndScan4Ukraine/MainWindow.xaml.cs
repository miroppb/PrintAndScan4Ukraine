using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.ViewModel;
using System.Windows;

namespace PrintAndScan4Ukraine
{
	/// <summary>
	/// Interaction logic for MainWindow.xaml
	/// </summary>
	public partial class MainWindow : Window
	{
		private readonly MainViewModel _viewmodel;

		public MainWindow()
		{
			// Load any previously chosen language before the UI is created.
			var savedLanguage = AppSettingsManager.GetLanguage();
			if (!string.IsNullOrWhiteSpace(savedLanguage))
				CodingSeb.Localization.Loc.Instance.CurrentLanguage = savedLanguage;

			var apiService = ApiService.Create();
			var mainDataProvider = new APIMainDataProvider(apiService);
			// Creating the view model starts the async access check. The window
			// is created immediately; commands stay disabled until it completes.
			_viewmodel = new MainViewModel(mainDataProvider);
			InitializeComponent();
			DataContext = _viewmodel;
		}
	}
}
