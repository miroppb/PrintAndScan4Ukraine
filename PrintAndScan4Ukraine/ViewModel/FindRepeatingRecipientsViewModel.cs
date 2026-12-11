using miroppb;
using PrintAndScan4Ukraine.Command;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Helpers;
using PrintAndScan4Ukraine.Model;
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Data;

namespace PrintAndScan4Ukraine.ViewModel
{
    public class FindRepeatingRecipientsViewModel : ClosableViewModel
    {
        public ObservableCollection<Export> RecentFiles { get; } =
        new ObservableCollection<Export>();

        public ObservableCollection<Package> OffendingPackages { get; } =
            new ObservableCollection<Package>();

        public ICollectionView GroupedPackages { get; private set; }

        private Export _SelectedFile = new();

        public Export SelectedFile
        {
            get => _SelectedFile;
            set
            {
                _SelectedFile = value;
                RaisePropertyChanged();
            }
        }

        public AsyncDelegateCommand ProcessFileCommand { get; }

        private readonly IPackageDataProvider _packageDataProvider;

        public FindRepeatingRecipientsViewModel(IPackageDataProvider packageDataProvider)
        {
            Libmiroppb.Log("Opened Find Repeating Recipients window");
            _packageDataProvider = packageDataProvider;
            ProcessFileCommand = new AsyncDelegateCommand(ProcessFileSafeAsync);

            var cvs = new CollectionViewSource { Source = OffendingPackages };
            cvs.GroupDescriptions.Add(new PropertyGroupDescription("Sender_Name"));
            cvs.GroupDescriptions.Add(new PropertyGroupDescription("Recipient_Phone"));

            GroupedPackages = cvs.View;

            GroupedPackages.GroupDescriptions.Clear();
            GroupedPackages.GroupDescriptions.Add(new PropertyGroupDescription("Sender_Name"));
            GroupedPackages.GroupDescriptions.Add(new PropertyGroupDescription("Recipient_Phone"));

            _ = LoadFilesSafeAsync();

        }

        private async Task LoadFilesSafeAsync()
        {
            try
            {
                await LoadFiles().ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // The window is closing.
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception loading recent exports");
            }
        }

        private async Task ProcessFileSafeAsync()
        {
            try
            {
                await ProcessFile().ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // The window is closing.
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception processing repeating recipients");
            }
        }

        private async Task LoadFiles()
        {
            var files = await _packageDataProvider.FindRecentExports(LifetimeToken);

            RecentFiles.Clear();
            foreach (var f in files)
                RecentFiles.Add(f);
        }

        private async Task ProcessFile()
        {
            if (SelectedFile == null)
                return;

            var export = await _packageDataProvider.DownloadExportAsync(SelectedFile.Id, LifetimeToken);
            var ids = await ReadAndExtractExport.ExtractPackageIdsFromExportAsync(export);

            var results = await _packageDataProvider.FindRepeatingRecipientsAsync(ids, cancellationToken: LifetimeToken);

            OffendingPackages.Clear();
            foreach (var p in results)
                OffendingPackages.Add(p);
        }
    }
}
