using PrintAndScan4Ukraine.ViewModel;
using System.Windows;

namespace PrintAndScan4Ukraine
{
    /// <summary>
    /// Interaction logic for FindRepeatingRecipientsWindow.xaml
    /// </summary>
    public partial class FindRepeatingRecipientsWindow : Window
    {
        public FindRepeatingRecipientsWindow(FindRepeatingRecipientsViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            viewModel.ClosingRequest += (sender, e) => Close();
            Closed += (_, _) => viewModel.CancelLifetime();
        }
    }
}
