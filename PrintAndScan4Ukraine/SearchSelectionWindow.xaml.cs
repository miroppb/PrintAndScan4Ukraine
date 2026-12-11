using PrintAndScan4Ukraine.ViewModel;
using System.Windows;

namespace PrintAndScan4Ukraine
{
	/// <summary>
	/// Interaction logic for SearchSelectionWindow.xaml
	/// </summary>
	public partial class SearchSelectionWindow : Window
	{
		public SearchViewModel ViewModel { get; }

		public SearchSelectionWindow(SearchViewModel viewModel)
		{
			InitializeComponent();
			ViewModel = viewModel;
			DataContext = ViewModel;
			ViewModel.ClosingRequest += (sender, e) => Close();
			Closed += (_, _) => ViewModel.CancelLifetime();
		}
	}
}
