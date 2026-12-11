using CodingSeb.Localization;
using miroppb;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.ViewModel;
using System;
using System.Windows;
using System.Windows.Input;

namespace PrintAndScan4Ukraine
{
    /// <summary>
    /// Interaction logic for HistoryWindow.xaml
    /// </summary>
    public partial class HistoryWindow : Window
    {
        private readonly HistoryViewModel _viewmodel;
        private Package? _packageToUse;

        public HistoryWindow(HistoryViewModel viewModel)
        {
            InitializeComponent();
            _viewmodel = viewModel;
            DataContext = _viewmodel;

            _viewmodel.ClosingRequest += (sender, e) => Close();
            Closed += (_, _) => _viewmodel.CancelLifetime();

            LstItems.MouseDoubleClick += LstItems_MouseDoubleClick;
            LstItems.KeyDown += LstItems_KeyDown;
        }

        private void LstItems_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            try
            {
                ReuseSelectedShipment();
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception selecting a previous shipment");
            }
        }

        private void LstItems_KeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.Key == Key.Enter)
                {
                    ReuseSelectedShipment();
                    e.Handled = true;
                }
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception selecting a previous shipment with the keyboard");
            }
        }

        private void ReuseSelectedShipment()
        {
            if (_viewmodel.SelectedShipment == null)
                return;

            if (MessageBox.Show(Loc.Tr("PAS4U.HistoryWindow.AreYouSureText", "Are you sure?"), "", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            // Capture it now: the ListView can clear its selection while the
            // window is closing, which used to make the caller see null.
            var package = _viewmodel.SelectedShipment;

            if (MessageBox.Show(Loc.Tr("PAS4U.HistoryWindow.ContentsText", "Contents?"), "", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.No)
            {
                package.Recipient_Contents = new();
            }
            if (MessageBox.Show(Loc.Tr("PAS4U.HistoryWindow.WeightText", "Weight?"), "", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.No)
            {
                package.Weight = null;
            }
            if (MessageBox.Show(Loc.Tr("PAS4U.HistoryWindow.ValueText", "Value?"), "", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.No)
            {
                package.Value = null;
            }

            _packageToUse = package;
            DoubleClicked = true;
            Close();
        }

        private void TxtSearch_KeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                if (e.Key == Key.Enter)
                {
                    // Enter in the search box just dismisses the window; no shipment is applied.
                    e.Handled = true;
                    Close();
                }
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception handling the history search box");
            }
        }

        public bool DoubleClicked = false;

        public Package? SelectedPackageToUse => _packageToUse;
    }
}
