using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.ViewModel;
using System.Collections.Generic;

namespace PrintAndScan4Ukraine.Services
{
    /// <summary>
    /// Owns window creation and navigation. View models ask this service to
    /// show a window instead of constructing one directly.
    /// </summary>
    public interface IWindowService
    {
        void ShowScanWindow();
        void ShowPrintWindow();

        /// <summary>Returns the package the user chose to reuse, or null.</summary>
        Package? ShowHistory(string senderName, IReadOnlyList<Package>? previousPackages);

        void ShowShipped(PackagesViewModel viewModel);
        void ShowAddNew(PackagesViewModel viewModel);
        void ShowArrived();
        void ShowDelivered();
        void ShowReportSelection(PackagesViewModel viewModel);

        /// <summary>Returns the package ID the user picked, or null.</summary>
        string? ShowSearchSelection(IReadOnlyCollection<string> packagesOnList);

        void ShowFindRepeatingRecipients(IPackageDataProvider dataProvider);
        void ShowEditPreviousShipment(PackagesViewModel viewModel, IPackageDataProvider dataProvider);
        void ShowVerifyPackages(PackagesViewModel viewModel);
        void ShowSearchResults(SearchViewModel viewModel);
    }
}
