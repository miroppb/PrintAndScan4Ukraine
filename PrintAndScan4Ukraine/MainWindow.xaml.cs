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

			string? apiToken = !string.IsNullOrEmpty(Secrets.ApiKey) ? Secrets.ApiKey : null;
			var apiService = new ApiService(apiToken);
			var mainDataProvider = new APIMainDataProvider(apiService);
			// Creating the view model runs access check and may prompt to switch
			// to Russian; doing this before InitializeComponent ensures the chosen
			// language is applied to the UI that is about to be created.
			_viewmodel = new MainViewModel(mainDataProvider, apiToken);
			InitializeComponent();
			DataContext = _viewmodel;
		}
	}
}
