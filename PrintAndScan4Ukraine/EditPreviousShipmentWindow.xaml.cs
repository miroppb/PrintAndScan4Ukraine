using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Services;
using PrintAndScan4Ukraine.ViewModel;
using System.Windows;

namespace PrintAndScan4Ukraine
{
    /// <summary>
    /// Interaction logic for EditPreviousShipmentWindow.xaml
    /// </summary>
    public partial class EditPreviousShipmentWindow : Window
    {
        readonly EditPreviousShipmentViewModel viewModel;
        public EditPreviousShipmentWindow(PackagesViewModel packagesViewModel, IPackageDataProvider packageDataProvider, IDialogService dialogs)
        {
            InitializeComponent();
            viewModel = new EditPreviousShipmentViewModel(packagesViewModel, packageDataProvider, dialogs);
            DataContext = viewModel;
            viewModel.ClosingRequest += (sender, e) => Close();
            Closed += (_, _) => viewModel.CancelLifetime();
        }
    }
}
