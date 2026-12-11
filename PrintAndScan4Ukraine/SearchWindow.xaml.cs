using CodingSeb.Localization;
using PrintAndScan4Ukraine.ViewModel;
using System.Windows;
using System.Windows.Input;

namespace PrintAndScan4Ukraine
{
	/// <summary>
	/// Interaction logic for SearchWindow.xaml
	/// </summary>
	public partial class SearchWindow : Window
	{
		private readonly SearchViewModel viewModel;
		public SearchWindow(SearchViewModel _viewmodel)
		{
			InitializeComponent();
			viewModel = _viewmodel;
			DataContext = _viewmodel;
			_viewmodel.ClosingRequest += (sender, e) => Close();

			LstItems.MouseDoubleClick += LstItems_MouseDoubleClick;
			LstItems.KeyDown += LstItems_KeyDown;
		}

		private void LstItems_MouseDoubleClick(object sender, MouseButtonEventArgs e)
		{
			try
			{
				OpenSelectedPackage();
			}
			catch (System.Exception ex)
			{
				miroppb.Libmiroppb.Log(ex, "Exception opening the selected package");
			}
		}

		private void LstItems_KeyDown(object sender, KeyEventArgs e)
		{
			try
			{
				if (e.Key == Key.Enter)
					OpenSelectedPackage();
			}
			catch (System.Exception ex)
			{
				miroppb.Libmiroppb.Log(ex, "Exception opening the selected package");
			}
		}

		private void OpenSelectedPackage()
		{
			// A double click on empty list space has no selected item.
			if (viewModel.SelectedShipment == null)
				return;

			string packageId = viewModel.SelectedShipment.PackageId;
			if (!viewModel.PackagesOnList.Contains(packageId))
			{
				MessageBox.Show(Loc.Tr("PAS4U.SearchSelectionWindow.PackageNotOnList", "This package isn't on the list"),
					Loc.Tr("PAS4U.SearchWindow.PackageNotOnListTitle", "Selected package isn't on the list, and can't be displayed"));
				return;
			}

			viewModel.SelectedPackageId = packageId;

			viewModel.ExecuteCloseCommand();
		}
	}
}
