using miroppb;
using PrintAndScan4Ukraine.Command;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Helpers;
using PrintAndScan4Ukraine.Model;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;

namespace PrintAndScan4Ukraine.ViewModel
{
    public class EditPreviousShipmentViewModel : ClosableViewModel, INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        protected virtual void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private readonly PackagesViewModel MainViewModel;
        private readonly IPackageDataProvider _packageDataProvider;

        public DelegateCommand LoadShipmentCommand { get; }
        public DelegateCommand CancelCommand { get; }


        public EditPreviousShipmentViewModel(PackagesViewModel packagesViewModel, IPackageDataProvider packageDataProvider)
        {
            Libmiroppb.Log("Opened Edit Previous Shipment window");
            MainViewModel = packagesViewModel;
            _packageDataProvider = packageDataProvider;
            LoadShipmentCommand = new DelegateCommand(_ => _ = LoadShipmentSafeAsync(), () => SelectedExport != null);
            CancelCommand = new DelegateCommand(Cancel, () => true);

            _ = LoadExportsSafeAsync();
        }

        // Fire-and-forget wrappers observe exceptions instead of crashing the app.
        // They deliberately do not use ConfigureAwait(false): the view model is
        // created on the UI thread and all bound collections must be updated there.
        private async Task LoadExportsSafeAsync()
        {
            try
            {
                var files = await _packageDataProvider.FindRecentExports().ConfigureAwait(true);

                Exports.Clear();
                foreach (var f in files)
                    Exports.Add(f);
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception loading recent exports");
            }
        }

        private async Task LoadShipmentSafeAsync()
        {
            try
            {
                await LoadShipment().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception loading a previous shipment");
                MessageBox.Show("The previous shipment could not be loaded. Please try again.");
            }
        }

        private void Cancel()
        {
            OnClosingRequest();
        }

        private async Task LoadShipment()
        {
            if (MessageBox.Show("You're about to load a previous shipment. This will clear the current list of packages and replace it with the packages from the selected export. Make sure you have saved any unsaved work before proceeding.",
                "Confirm Load Previous Shipment", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                return;

            if (SelectedExport == null || PreviewPackageIds.Count == 0)
                return;

            Libmiroppb.Log("Loading previous shipment with export ID: " + SelectedExport.Id);

            // Fetch before touching the current list so a failed request does not
            // leave the user with an empty package list.
            var updatedPackages = await _packageDataProvider.GetPackagesAsync([.. PreviewPackageIds]).ConfigureAwait(true);
            var fetched = updatedPackages?.ToList() ?? [];
            if (fetched.Count == 0)
            {
                MessageBox.Show("No packages were found for this shipment.");
                return;
            }

            MainViewModel.Packages.Clear();
            MainViewModel.EditingPreviousShipment = true;
            foreach (var item in fetched)
                MainViewModel.Packages.Add(item);

            OnClosingRequest();
        }

        public ObservableCollection<Export> Exports { get; } = new();

        private Export? _SelectedExport;

        public Export? SelectedExport
        {
            get => _SelectedExport;
            set
            {
                if (ReferenceEquals(_SelectedExport, value)) return;
                _SelectedExport = value;

                RaisePropertyChanged();
                _ = OnSelectedExportChangedSafeAsync();
            }
        }

        private async Task OnSelectedExportChangedSafeAsync()
        {
            try
            {
                await OnSelectedExportChanged().ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception previewing the selected export");
                MessageBox.Show("The selected export could not be previewed.");
            }
        }

        private async Task OnSelectedExportChanged()
        {
            var export = SelectedExport;
            if (export == null)
                return;

            LoadShipmentCommand.RaiseCanExecuteChanged();

            var fullExport = await _packageDataProvider.DownloadExportAsync(export.Id).ConfigureAwait(true);
            var ids = await ReadAndExtractExport.ExtractPackageIdsFromExportAsync(fullExport).ConfigureAwait(true);

            // The selection may have changed while the export was downloading.
            if (!ReferenceEquals(SelectedExport, export))
                return;

            PreviewPackageIds.Clear();
            foreach (var id in ids)
                PreviewPackageIds.Add(id);

            RaisePropertyChanged(nameof(PreviewPackageIds));
            RaisePropertyChanged(nameof(PreviewCount));
            LoadShipmentCommand.RaiseCanExecuteChanged();
        }

        public ObservableCollection<string> PreviewPackageIds { get; } = new();
        public int PreviewCount => PreviewPackageIds.Count;

    }
}
