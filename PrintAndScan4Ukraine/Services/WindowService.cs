using Microsoft.Extensions.DependencyInjection;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.ViewModel;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace PrintAndScan4Ukraine.Services
{
    /// <summary>
    /// Creates and shows windows. Keeping this in one place means view models
    /// never need to know concrete window types or service construction.
    /// </summary>
    public sealed class WindowService(IServiceProvider provider) : IWindowService
    {
        public void ShowScanWindow() => provider.GetRequiredService<ScanWindow>().ShowDialog();

        public void ShowPrintWindow() => provider.GetRequiredService<PrintWindow>().ShowDialog();

        public Package? ShowHistory(string senderName, IReadOnlyList<Package>? previousPackages)
        {
            var viewModel = new HistoryViewModel
            {
                SenderName = string.Format(CodingSeb.Localization.Loc.Tr("PAS4U.HistoryWindow.TopText", "Sender {0}"), senderName),
                PreviousShipments = new ObservableCollection<Package>(previousPackages ?? Array.Empty<Package>())
            };

            var window = new HistoryWindow(viewModel);
            window.ShowDialog();
            return window.DoubleClicked ? window.SelectedPackageToUse : null;
        }

        public void ShowShipped(PackagesViewModel viewModel) => new MarkAsShippedWindow(viewModel).ShowDialog();

        public void ShowAddNew(PackagesViewModel viewModel) => new ScanNewWindow(viewModel).ShowDialog();

        public void ShowArrived() => provider.GetRequiredService<MarkAsArrivedWindow>().ShowDialog();

        public void ShowDelivered() => provider.GetRequiredService<MarkAsDeliveredWindow>().ShowDialog();

        public void ShowReportSelection(PackagesViewModel viewModel) => new ReportSelection(viewModel).ShowDialog();

        public string? ShowSearchSelection(IReadOnlyCollection<string> packagesOnList)
        {
            var window = provider.GetRequiredService<SearchSelectionWindow>();
            window.ViewModel.PackagesOnList = packagesOnList.ToList();
            window.ViewModel.SelectedPackageId = null;
            window.ShowDialog();
            return window.ViewModel.SelectedPackageId;
        }

        public void ShowFindRepeatingRecipients(IPackageDataProvider dataProvider)
            => new FindRepeatingRecipientsWindow(new FindRepeatingRecipientsViewModel(dataProvider)).ShowDialog();

        public void ShowEditPreviousShipment(PackagesViewModel viewModel, IPackageDataProvider dataProvider)
            => new EditPreviousShipmentWindow(viewModel, dataProvider, provider.GetRequiredService<IDialogService>()).ShowDialog();

        public void ShowVerifyPackages(PackagesViewModel viewModel) => new VerifyScanWindow2(viewModel).ShowDialog();

        public void ShowSearchResults(SearchViewModel viewModel) => new SearchWindow(viewModel).ShowDialog();
    }
}
