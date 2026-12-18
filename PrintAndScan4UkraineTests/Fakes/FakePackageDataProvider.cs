using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Model;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PrintAndScan4UkraineTests.Fakes
{
    /// <summary>
    /// In-memory data provider for view-model tests. Every member has a sane
    /// default; set the matching handler to control a specific call.
    /// </summary>
    public sealed class FakePackageDataProvider : IPackageDataProvider
    {
        public Func<string, bool, bool, bool, string?, CancellationToken, Task<IEnumerable<Package>?>>? GetByNameAsyncHandler { get; set; }
        public Func<string?, string?, int, CancellationToken, Task<PackageSyncPage>>? GetPackageChangesHandler { get; set; }
        public Func<List<Package>, int, CancellationToken, Task<bool>>? UpdateRecordsHandler { get; set; }
        public Func<string, CancellationToken, Task<IEnumerable<Package_Status>?>>? GetStatusByPackageHandler { get; set; }
        public Func<CancellationToken, Task<DateTimeOffset>>? GetServerDateUtcHandler { get; set; }
        public Func<string, CancellationToken, Task<bool>>? VerifyIfExistsHandler { get; set; }
        public Func<List<Package_Status>, CancellationToken, Task<bool>>? InsertRecordStatusHandler { get; set; }
        public Func<List<string>, bool, CancellationToken, Task<IEnumerable<Package>>>? GetPackagesHandler { get; set; }

        public int UpdateRecordsCalls { get; private set; }
        public int GetAllStatusesCalls { get; private set; }

        public Task<IEnumerable<Package>?> GetAllAsync(bool initialLoad, CancellationToken cancellationToken = default)
            => Task.FromResult<IEnumerable<Package>?>(Enumerable.Empty<Package>());

        public Task<PackageSyncPage> GetPackageChangesAsync(string? since, string? cursor, int limit = 500, CancellationToken cancellationToken = default)
            => GetPackageChangesHandler?.Invoke(since, cursor, limit, cancellationToken)
               ?? Task.FromResult(new PackageSyncPage());

        public void ApplyPackageChanges(ObservableCollection<Package> packages, Package? currentlySelected, IEnumerable<Package> changed)
        {
        }

        public Task<IEnumerable<Package>?> GetByNameAsync(string senderName, bool senderOnly = true, bool useArchive = false, bool latestPerRecipient = false, string? excludePackageId = null, CancellationToken cancellationToken = default)
            => GetByNameAsyncHandler?.Invoke(senderName, senderOnly, useArchive, latestPerRecipient, excludePackageId, cancellationToken)
               ?? Task.FromResult<IEnumerable<Package>?>(Enumerable.Empty<Package>());

        public Task<IEnumerable<Package_Status>?> GetAllStatuses(List<string> ids, bool useArchive = false, CancellationToken cancellationToken = default)
        {
            GetAllStatusesCalls++;
            return Task.FromResult<IEnumerable<Package_Status>?>(Enumerable.Empty<Package_Status>());
        }

        public Task<IEnumerable<Package_Status>?> GetStatusByPackage(string packageid, CancellationToken cancellationToken = default)
            => GetStatusByPackageHandler?.Invoke(packageid, cancellationToken)
               ?? Task.FromResult<IEnumerable<Package_Status>?>(Enumerable.Empty<Package_Status>());

        public Task<IEnumerable<Package>?> GetPackagesByDateAndLastStatusAsync(DateTime start, DateTime end, int status, CancellationToken cancellationToken = default)
            => Task.FromResult<IEnumerable<Package>?>(Enumerable.Empty<Package>());

        public Task<bool> InsertRecord(Package package, CancellationToken cancellationToken = default)
            => Task.FromResult(true);

        public Task<bool> VerifyIfExists(string packageid, CancellationToken cancellationToken = default)
            => VerifyIfExistsHandler?.Invoke(packageid, cancellationToken) ?? Task.FromResult(false);

        public Task<bool> ReloadPackagesAndUpdateIfChanged(ObservableCollection<Package> packages, Package CurrentlySelected, CancellationToken cancellationToken = default)
            => Task.FromResult(true);

        public Task<bool> UpdateRecords(List<Package> package, int type = 0, CancellationToken cancellationToken = default)
        {
            UpdateRecordsCalls++;
            return UpdateRecordsHandler?.Invoke(package, type, cancellationToken) ?? Task.FromResult(true);
        }

        public Task<bool> InsertRecordStatus(List<Package_Status> package_statuses, CancellationToken cancellationToken = default)
            => InsertRecordStatusHandler?.Invoke(package_statuses, cancellationToken) ?? Task.FromResult(true);

        public Task<IEnumerable<MissingPackages>> FindMissingPackages(List<string> barcodesNotInPackages, CancellationToken cancellationToken = default)
            => Task.FromResult<IEnumerable<MissingPackages>>(Enumerable.Empty<MissingPackages>());

        public Task<IEnumerable<Users>> GetUserIDsAndNames(CancellationToken cancellationToken = default)
            => Task.FromResult<IEnumerable<Users>>(Enumerable.Empty<Users>());

        public Task<IEnumerable<Package>> GetPackageAsync(string packageid, bool useArchive, CancellationToken cancellationToken = default)
            => Task.FromResult<IEnumerable<Package>>(Enumerable.Empty<Package>());

        public Task<IEnumerable<Package>> GetPackagesAsync(List<string> packages, bool useArchive = false, CancellationToken cancellationToken = default)
            => GetPackagesHandler?.Invoke(packages, useArchive, cancellationToken)
               ?? Task.FromResult<IEnumerable<Package>>(Enumerable.Empty<Package>());

        public List<Package_less> MapPackagesAndStatusesToLess(IEnumerable<Package> packages, IEnumerable<Package_Status> statuses)
            => new();

        public Task<DateTime> GetServerDate(CancellationToken cancellationToken = default)
            => Task.FromResult(DateTime.Now);

        public Task<DateTimeOffset> GetServerDateUtc(CancellationToken cancellationToken = default)
            => GetServerDateUtcHandler?.Invoke(cancellationToken) ?? Task.FromResult(DateTimeOffset.UtcNow);

        public Task<long> UploadExportedFile(string fileName, CancellationToken cancellationToken = default)
            => Task.FromResult(1L);

        public Task<IEnumerable<Package>> FindRepeatingRecipientsAsync(List<string> package_ids, int max_allowed = 3, CancellationToken cancellationToken = default)
            => Task.FromResult<IEnumerable<Package>>(Enumerable.Empty<Package>());

        public Task<IEnumerable<Export>> FindRecentExports(CancellationToken cancellationToken = default)
            => Task.FromResult<IEnumerable<Export>>(Enumerable.Empty<Export>());

        public Task<Export> DownloadExportAsync(int id, CancellationToken cancellationToken = default)
            => Task.FromResult(new Export());
    }
}
