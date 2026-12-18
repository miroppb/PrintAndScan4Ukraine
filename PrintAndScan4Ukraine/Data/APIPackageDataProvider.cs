using CodingSeb.Localization;
using miroppb;
using Newtonsoft.Json;
using PrintAndScan4Ukraine.Data.Dto;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.Services;
using ServiceStack;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PrintAndScan4Ukraine.Data
{
    public class APIPackageDataProvider : IPackageDataProvider
    {
        private static readonly Regex PackageIdPattern = new("^cv\\d{7,9}us$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static bool IsValidPackageId(string? id)
            => !string.IsNullOrWhiteSpace(id) && PackageIdPattern.IsMatch(id.Trim());

        private readonly HttpClient _httpClient;
        private readonly IDialogService _dialogs;

        public APIPackageDataProvider(IApiService apiService, IDialogService? dialogService = null)
        {
            _httpClient = apiService.Client;
            _dialogs = dialogService ?? NullDialogService.Instance;
        }

        /// <summary>
        /// GET with a short retry for dropped keep-alive connections. A stale
        /// pooled connection surfaces as HttpRequestException ("existing
        /// connection was forcibly closed"); the failed socket is discarded, so
        /// the next attempt opens a fresh one. Only use this for idempotent
        /// requests.
        /// </summary>
        private async Task<HttpResponseMessage> GetWithRetryAsync(string url, CancellationToken cancellationToken, int maxAttempts = 3)
        {
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return await _httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException ex) when (attempt < maxAttempts && !cancellationToken.IsCancellationRequested)
                {
                    Libmiroppb.Log($"GET {url} failed (attempt {attempt}/{maxAttempts}): {ex.Message}", Libmiroppb.LogType.Error);
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken).ConfigureAwait(false);
                }
            }
        }

        public async Task<IEnumerable<MissingPackages>> FindMissingPackages(List<string> barcodesNotInPackages, CancellationToken cancellationToken = default)
        {
            var requestBody = new { barcodes = barcodesNotInPackages };

            var response = await _httpClient.PostAsJsonAsync("/find-missing-packages", requestBody, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                Libmiroppb.Log($"Failed to get missing packages: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                _dialogs.ShowError($"Failed to get missing packages: {response.StatusCode} - {error}");
                return new List<MissingPackages>();
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return PackageMapper.ToModels(JsonConvert.DeserializeObject<List<MissingPackageDto>>(json));
        }

        public async Task<IEnumerable<Package>?> GetAllAsync(bool initialLoad, CancellationToken cancellationToken = default)
        {
            Libmiroppb.Log($"Get List of Packages{(initialLoad ? "" : " for a refresh")}");
            IEnumerable<Package> packages = [];
            try
            {
                var response = await GetWithRetryAsync("/packages", cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    string error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Failed to get packages: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                    _dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}1:\n{error}");
                    return packages;
                }

                var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var result = JsonConvert.DeserializeObject<List<PackageDto>>(json);
                packages = PackageMapper.ToModels(result);
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, $"There is no connection to: {AppSettingsManager.ApiBaseUrl}");
                _dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}1:\n{ex.Message}");
            }

            return packages;
        }

        public async Task<PackageSyncPage> GetPackageChangesAsync(string? since, string? cursor, int limit = 500, CancellationToken cancellationToken = default)
        {
            try
            {
                var url = $"/packages/sync?limit={limit}";
                if (!string.IsNullOrWhiteSpace(since))
                    url += $"&since={Uri.EscapeDataString(since)}";
                if (!string.IsNullOrWhiteSpace(cursor))
                    url += $"&cursor={Uri.EscapeDataString(cursor)}";

                var response = await GetWithRetryAsync(url, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    string error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Failed to get package changes: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                    return new PackageSyncPage { Success = false };
                }

                var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var page = JsonConvert.DeserializeObject<PackageSyncPageDto>(json) ?? new PackageSyncPageDto();
                return PackageMapper.ToModel(page);
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception in GetPackageChangesAsync");
                return new PackageSyncPage { Success = false };
            }
        }

        public void ApplyPackageChanges(ObservableCollection<Package> packages, Package? currentlySelected, IEnumerable<Package> changed)
        {
            if (changed == null) return;

            foreach (var package in changed)
            {
                if (package.Removed)
                {
                    var existing = packages.FirstOrDefault(x => x.Id == package.Id || x.PackageId == package.PackageId);
                    if (existing != null)
                    {
                        if (currentlySelected == null || !IsSamePackage(existing, currentlySelected))
                        {
                            packages.Remove(existing);
                        }
                        else
                        {
                            // Do not yank the package out from under the user, but do
                            // mark it removed so a later save cannot resurrect it.
                            existing.Removed = true;
                        }
                    }
                    continue;
                }

                var fromPrevious = packages.FirstOrDefault(x => x.Id == package.Id || x.PackageId == package.PackageId);
                if (fromPrevious != null)
                {
                    if (currentlySelected != null && IsSamePackage(fromPrevious, currentlySelected))
                    {
                        continue;
                    }

                    var (same, variances) = ComparePackages(fromPrevious, package);
                    if (!same)
                    {
                        ReplaceProperties(fromPrevious, variances);
                    }
                }
                else
                {
                    packages.Add(package);
                }
            }
        }

        private static bool IsSamePackage(Package? a, Package? b)
            => a != null && b != null &&
               (a.Id == b.Id || (!string.IsNullOrWhiteSpace(a.PackageId) && a.PackageId == b.PackageId));

        public async Task<IEnumerable<Package_Status>?> GetAllStatuses(List<string> ids, bool useArchive = false, CancellationToken cancellationToken = default)
        {
            Libmiroppb.Log("Get List of Packages Statuses");

            IEnumerable<Package_Status>? statuses = [];

            try
            {
                var requestBody = new { ids, use_archive = useArchive };

                var response = await _httpClient.PostAsJsonAsync("/package-statuses", requestBody, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    statuses = PackageMapper.ToModels(JsonConvert.DeserializeObject<List<PackageStatusDto>>(json));
                }
                else
                {
                    string error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Server returned error: {error}");
                    _dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
                }
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception in GetAllStatuses");
                _dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}2:\n{ex.Message}");
            }

            return statuses;
        }

        public async Task<IEnumerable<Package>?> GetByNameAsync(string senderName, bool senderOnly = true, bool useArchive = false, bool latestPerRecipient = false, string? excludePackageId = null, CancellationToken cancellationToken = default)
        {
            var payload = new
            {
                sender_name = senderName,
                sender_only = senderOnly,
                use_archive = useArchive,
                latest_per_recipient = latestPerRecipient,
                exclude_package_id = excludePackageId
            };

            try
            {
                var response = await _httpClient.PostAsJsonAsync("/packages-by-name", payload, cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Failed to get packages by name: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                    _dialogs.ShowError($"API call failed: {response.StatusCode} - {error}");
                    return [];
                }

                var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var packages = PackageMapper.ToModels(JsonConvert.DeserializeObject<List<PackageDto>>(json));

                return packages;
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception in GetByNameAsync");
                _dialogs.ShowError($"{Loc.Tr("PAS4U.SearchSelectionWindow.Error", "Error occured")}3:\n{ex.Message}");
                return [];
            }
        }

        public async Task<IEnumerable<Package>> GetPackageAsync(string packageid, bool useArchive, CancellationToken cancellationToken = default)
        {
            var payload = new
            {
                packageid,
                use_archive = useArchive
            };

            var response = await _httpClient.PostAsJsonAsync("/package-by-id", payload, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                Libmiroppb.Log($"Failed to get package: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                _dialogs.ShowError($"Failed to get package: {response.StatusCode} - {error}");
                return [];
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return PackageMapper.ToModels(JsonConvert.DeserializeObject<List<PackageDto>>(json));
        }

        public async Task<IEnumerable<Package>> GetPackagesAsync(List<string> package_ids, bool useArchive = false, CancellationToken cancellationToken = default)
        {
            if (package_ids == null || package_ids.Count == 0)
                return [];

            var payload = new
            {
                package_ids,
                use_archive = useArchive
            };

            var response = await _httpClient.PostAsJsonAsync("/packages-batch", payload, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                Libmiroppb.Log($"Failed to get packages batch: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                _dialogs.ShowError($"Failed to get packages: {response.StatusCode} - {error}");
                return [];
            }

            var responseContent = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return PackageMapper.ToModels(JsonConvert.DeserializeObject<List<PackageDto>>(responseContent));
        }

        public async Task<IEnumerable<Package>?> GetPackagesByDateAndLastStatusAsync(DateTime start_date, DateTime end_date, int status_code, CancellationToken cancellationToken = default)
        {
            var payload = new
            {
                start_date,
                end_date,
                status_code
            };

            var response = await _httpClient.PostAsJsonAsync("/packages-by-date-and-status", payload, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                Libmiroppb.Log($"Error retrieving packages: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                return [];
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return PackageMapper.ToModels(JsonConvert.DeserializeObject<List<PackageDto>>(json));
        }

        public async Task<DateTime> GetServerDate(CancellationToken cancellationToken = default)
        {
            try
            {
                var response = await GetWithRetryAsync("/server-date", cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Failed to get server date: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                    _dialogs.ShowError($"Failed to get server date: {response.StatusCode} - {error}");
                    return DateTime.Now;
                }

                var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var result = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                if (result != null && result.TryGetValue("server_time", out var serverTime) &&
                    DateTime.TryParse(serverTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    return parsed;

                return DateTime.Now;
            }
            catch (Exception ex)
            {
                // Never let a network/API failure escape into an async void caller.
                Libmiroppb.Log(ex, "Exception in GetServerDate");
                return DateTime.Now;
            }
        }

        public async Task<DateTimeOffset> GetServerDateUtc(CancellationToken cancellationToken = default)
        {
            try
            {
                var response = await GetWithRetryAsync("/server-date", cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Failed to get server date: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                    return DateTimeOffset.UtcNow;
                }

                var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var result = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);

                // Preferred: UTC from the server (no timezone guessing).
                if (result != null && result.TryGetValue("server_time_utc", out var utcText) &&
                    DateTimeOffset.TryParse(utcText, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc))
                    return utc.ToUniversalTime();

                // Backwards compatibility with servers that only return local time.
                if (result != null && result.TryGetValue("server_time", out var localText) &&
                    DateTime.TryParse(localText, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
                    return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));

                return DateTimeOffset.UtcNow;
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception in GetServerDateUtc");
                return DateTimeOffset.UtcNow;
            }
        }

        public async Task<IEnumerable<Package_Status>?> GetStatusByPackage(string packageid, CancellationToken cancellationToken = default)
        {
            Libmiroppb.Log($"Get List of Package Statuses for {packageid}");
            IEnumerable<Package_Status>? statuses = [];
            try
            {
                var response = await GetWithRetryAsync($"/package-status?packageid={Uri.EscapeDataString(packageid)}", cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    statuses = PackageMapper.ToModels(JsonConvert.DeserializeObject<List<PackageStatusDto>>(json));
                }
                else
                {
                    string error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Server returned error: {error}");
                    _dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
                }
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception in GetStatusByPackage");
                _dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
            }
            return statuses;
        }

        public async Task<IEnumerable<Users>> GetUserIDsAndNames(CancellationToken cancellationToken = default)
        {
            var response = await GetWithRetryAsync("/user-ids-and-names", cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                Libmiroppb.Log($"Error retrieving user IDs and names: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                return [];
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return PackageMapper.ToModels(JsonConvert.DeserializeObject<List<UserDto>>(json));
        }

        public async Task<bool> InsertRecord(Package package, CancellationToken cancellationToken = default)
        {
            Libmiroppb.Log($"Inserting package: {package.PackageId}");

            try
            {
                var requestBody = new
                {
                    packageid = package.PackageId,
                    sender_name = package.Sender_Name,
                    sender_address = package.Sender_Address,
                    sender_phone = package.Sender_Phone,
                    recipient_name = package.Recipient_Name,
                    recipient_address = package.Recipient_Address,
                    recipient_phone = package.Recipient_Phone,
                    weight = package.Weight,
                    value = package.Value,
                    contents = PackageMapper.SerializeContents(package.Recipient_Contents),
                    delivery = package.Delivery,
                    removed = false
                };

                var response = await _httpClient.PostAsJsonAsync("/insert-package", requestBody, cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return true;
                }
                else
                {
                    var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Failed to insert package: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                    return false;
                }
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Failed to insert into database");
                return false;
            }
        }

        public async Task<bool> InsertRecordStatus(List<Package_Status> statuses, CancellationToken cancellationToken = default)
        {
            try
            {
                var payload = statuses.Select(p => new
                {
                    id = p.Id,
                    packageid = p.PackageId,
                    createdbyuser = p.Createdbyuser,
                    createddate = p.CreatedDate,
                    status = p.Status
                });

                var response = await _httpClient.PostAsJsonAsync("/insert-package-statuses", payload, cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Failed to insert statuses: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception in InsertRecordStatus");
                return false;
            }
        }

        public List<Package_less> MapPackagesAndStatusesToLess(IEnumerable<Package> packages, IEnumerable<Package_Status> statuses)
        {
            // Map directly instead of serializing each package to JSON and back.
            List<Package_less> list = [];
            foreach (Package package in packages)
            {
                List<string> output = [];
                foreach (var item in package.Recipient_Contents)
                    output.Add($"{item.Name}: {item.Amount}");

                List<string> so = [];
                foreach (var status in statuses.Where(s => s.PackageId == package.PackageId))
                    so.Add(status.ToString());

                list.Add(new Package_less
                {
                    PackageId = package.PackageId,
                    Sender_Name = package.Sender_Name,
                    Sender_Address = package.Sender_Address,
                    Sender_Phone = package.Sender_Phone,
                    Recipient_Name = package.Recipient_Name,
                    Recipient_Address = package.Recipient_Address,
                    Recipient_Phone = package.Recipient_Phone,
                    Weight = package.Weight,
                    Value = package.Value,
                    Delivery = package.Delivery ? "true" : "false",
                    Contents = output.Join(Environment.NewLine),
                    Statuses = so.Join(Environment.NewLine)
                });
            }
            return list;
        }

        public async Task<bool> ReloadPackagesAndUpdateIfChanged(ObservableCollection<Package> packages, Package CurrentlySelected, CancellationToken cancellationToken = default)
        {
            if (CurrentlySelected == null) return false;
            IEnumerable<Package>? RefreshedPackages = await GetAllAsync(false, cancellationToken).ConfigureAwait(false);
            if (RefreshedPackages != null)
            {
                foreach (Package package in RefreshedPackages.ToList())
                {
                    Package? FromPrevious = packages.FirstOrDefault(x => x.Id == package.Id);
                    if (FromPrevious != null)
                    {
                        (bool, List<Variance>) Ret = ComparePackages(FromPrevious, package);
                        if (!Ret.Item1)
                        {
                            if (FromPrevious == CurrentlySelected ||
                                (CurrentlySelected != null &&
                                 (package.Id == CurrentlySelected.Id || package.PackageId == CurrentlySelected.PackageId)))
                            {
                                continue;
                            }

                            ReplaceProperties(FromPrevious, Ret.Item2);
                        }
                    }
                }
            }
            return true;
        }

        private static readonly HashSet<string> PersistedPackageProperties =
        [
            nameof(Package.PackageId),
            nameof(Package.Sender_Name),
            nameof(Package.Sender_Address),
            nameof(Package.Sender_Phone),
            nameof(Package.Recipient_Name),
            nameof(Package.Recipient_Address),
            nameof(Package.Recipient_Phone),
            nameof(Package.Weight),
            nameof(Package.Value),
            nameof(Package.Recipient_Contents),
            nameof(Package.Delivery)
        ];

        private static void ReplaceProperties(Package? FromPrevious, List<Variance> Variances)
        {
            if (FromPrevious == null) return;

            foreach (Variance v in Variances)
            {
                if (string.IsNullOrEmpty(v.Prop) || !PersistedPackageProperties.Contains(v.Prop))
                    continue;

                if (v.Prop == nameof(Package.Recipient_Contents))
                {
                    if (v.ValB is ObservableCollection<Contents> contents)
                        FromPrevious.Recipient_Contents = new ObservableCollection<Contents>(contents);
                    continue;
                }

                PropertyInfo? pi = FromPrevious.GetType().GetProperty(v.Prop);
                if (pi == null) continue;

                var current = pi.GetValue(FromPrevious, null);
                var newVal = v.ValB;

                if (!object.Equals(current, newVal))
                {
                    pi.SetValue(FromPrevious, newVal, null);
                }
            }
        }

        private static (bool, List<Variance>) ComparePackages(Package p, Package n)
        {
            // Only persisted fields matter for a refresh. Transient UI state such as
            // Modified, NewPackageId or Total must never be copied from the server.
            List<Variance> rt = p.Compare(n)
                .Where(v => v.Prop != null && PersistedPackageProperties.Contains(v.Prop))
                .ToList();

            // The contents collection is a different instance on every mapping;
            // treat equal JSON as unchanged so refreshes do not rebuild it.
            rt.RemoveAll(v => v.Prop == nameof(Package.Recipient_Contents) &&
                PackageMapper.SerializeContents(v.ValA as IEnumerable<Contents>) ==
                PackageMapper.SerializeContents(v.ValB as IEnumerable<Contents>));

            return (rt.Count == 0, rt);
        }

        public async Task<bool> UpdateRecords(List<Package> packages, int type = 0, CancellationToken cancellationToken = default)
        {
            try
            {
                var packageIds = string.Join(", ", packages.Select(p => p.PackageId));
                if (type == -2)
                {
                    Libmiroppb.Log($"Saving Removed Records: {packageIds}");
                }
                else
                {
                    Libmiroppb.Log($"Saving {(type == -1 ? "Previous" : "Current")} Records: {packageIds}");
                }

                foreach (var p in packages)
                {
                    if (p.PackageIDModified && string.IsNullOrWhiteSpace(p.NewPackageId))
                    {
                        Libmiroppb.Log($"Attempt to change Package ID {p.PackageId} to an empty string");
                        _dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.PackageIdEmpty", "Package ID is empty. Not saving.")}");
                        return false;
                    }

                    if (p.PackageIDModified)
                    {
                        var newPackageIdLocal = p.NewPackageId?.Trim().ToLowerInvariant();
                        bool forceSave = true;

                        if (!IsValidPackageId(newPackageIdLocal))
                        {
                            forceSave = _dialogs.Confirm(
                                string.Format(Loc.Tr("PAS4U.MainWindow.NewWrongPackageIDFormat", "New Package ID isn't in the correct format:\n\nScanned: {0}\n\nAppropriate: CV#########US\n\n Force save?"), newPackageIdLocal),
                                "Incorrect format", DialogIcon.Warning);
                        }

                        if (!forceSave) return false;

                        Libmiroppb.Log($"Package ID updated from {p.PackageId} to {newPackageIdLocal}");
                    }
                }

                var payload = packages.Select(p => new
                {
                    id = p.Id,
                    packageid = p.PackageId,
                    newpackageid = p.NewPackageId?.ToLower(),
                    packageidmodified = p.PackageIDModified,

                    sender_name = p.Sender_Name,
                    sender_address = p.Sender_Address,
                    sender_phone = p.Sender_Phone,
                    recipient_name = p.Recipient_Name,
                    recipient_address = p.Recipient_Address,
                    recipient_phone = p.Recipient_Phone,
                    weight = p.Weight,
                    value = p.Value,
                    contents = JsonConvert.SerializeObject(p.Recipient_Contents),
                    delivery = p.Delivery,
                    removed = p.Removed
                }).ToList();

                // The endpoint updates rows by id with the same values, so a
                // retry after a dropped connection is safe (and necessary when
                // the server committed but the response never arrived).
                string payloadJson = JsonConvert.SerializeObject(payload);
                const int maxAttempts = 3;
                HttpResponseMessage? response = null;

                for (int attempt = 1; attempt <= maxAttempts; attempt++)
                {
                    using var content = new StringContent(payloadJson, Encoding.UTF8, "application/json");
                    try
                    {
                        response = await _httpClient.PostAsync("/update-packages", content, cancellationToken).ConfigureAwait(false);
                        break;
                    }
                    catch (HttpRequestException ex) when (attempt < maxAttempts && !cancellationToken.IsCancellationRequested)
                    {
                        Libmiroppb.Log($"Updating packages failed (attempt {attempt}/{maxAttempts}): {ex.Message}", Libmiroppb.LogType.Error);
                        await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), cancellationToken).ConfigureAwait(false);
                    }
                }

                if (response == null)
                    return false;

                using (response)
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                        Libmiroppb.Log($"Failed to update records: {response.StatusCode} - {error}");
                        _dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
                        return false;
                    }
                }

                return true;
            }
            catch (OperationCanceledException)
            {
                // The window is closing; the packages stay marked as modified.
                return false;
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception in UpdateRecordsAsync");
                _dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
                return false;
            }
        }

        public async Task<long> UploadExportedFile(string fileName, CancellationToken cancellationToken = default)
        {
            try
            {
                var fileBytes = File.ReadAllBytes(fileName);
                var payload = new
                {
                    filename = Path.GetFileName(fileName),
                    content_base64 = Convert.ToBase64String(fileBytes)
                };

                var response = await _httpClient.PostAsJsonAsync("/upload-export", payload, cancellationToken).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Failed to upload export: {response.StatusCode} - {error}");
                    _dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
                    return -1;
                }

                var result = await response.Content.ReadFromJsonAsync<Dictionary<string, JsonElement>>(cancellationToken).ConfigureAwait(false);
                if (result != null && result.TryGetValue("id", out JsonElement idElement) && idElement.ValueKind == JsonValueKind.Number)
                {
                    return idElement.GetInt64();
                }

                return -1;
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Error in UploadExportedFileAsync");
                _dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
                return -1;
            }
        }

        public async Task<bool> VerifyIfExists(string packageid, CancellationToken cancellationToken = default)
        {
            Libmiroppb.Log($"Verifying if package exists: {packageid}");

            try
            {
                var response = await GetWithRetryAsync($"/package-exists?packageid={Uri.EscapeDataString(packageid)}", cancellationToken).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    string content = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    var json = JsonConvert.DeserializeObject<Dictionary<string, bool>>(content);
                    return json != null && json.TryGetValue("exists", out bool exists) && exists;
                }
                else
                {
                    var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    Libmiroppb.Log($"Server returned error: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                }
            }
            catch (Exception ex)
            {
                Libmiroppb.Log(ex, "Exception in VerifyIfExists");
            }

            return false;
        }

        public async Task<IEnumerable<Package>> FindRepeatingRecipientsAsync(List<string> package_list, int max_allowed = 3, CancellationToken cancellationToken = default)
        {
            if (package_list == null || package_list.Count == 0)
                return [];

            var payload = new
            {
                package_list,
                max_allowed
            };

            var response = await _httpClient.PostAsJsonAsync("/find-repeating-recipients", payload, cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                Libmiroppb.Log($"Failed to find repeating recipients: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                _dialogs.ShowError($"Failed to find repeating recipients: {response.StatusCode} - {error}");
                return [];
            }

            var responseContent = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return PackageMapper.ToModels(JsonConvert.DeserializeObject<List<PackageDto>>(responseContent));
        }

        public async Task<IEnumerable<Export>> FindRecentExports(CancellationToken cancellationToken = default)
        {
            var response = await GetWithRetryAsync("/uploaded-exports", cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                Libmiroppb.Log($"Failed to get recent exports: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                _dialogs.ShowError($"Failed to get recent exports: {response.StatusCode} - {error}");
                return [];
            }

            var responseContent = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return PackageMapper.ToModels(JsonConvert.DeserializeObject<List<ExportDto>>(responseContent));
        }

        public async Task<Export> DownloadExportAsync(int id, CancellationToken cancellationToken = default)
        {
            var response = await GetWithRetryAsync($"/export/{id}", cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                var error = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                Libmiroppb.Log($"Failed to download export: {response.StatusCode} - {error}", Libmiroppb.LogType.Error);
                _dialogs.ShowError($"Failed to download export: {response.StatusCode} - {error}");
                return new Export();
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return PackageMapper.ToModel(JsonConvert.DeserializeObject<ExportDto>(json) ?? new ExportDto());
        }

        public static string StatusToText(int status)
        {
            switch (status)
            {
                case 1:
                    return Loc.Tr("PAS4U.Export.Status.1", "Scanned New");
                case 2:
                    return Loc.Tr("PAS4U.Export.Status.2", "Scanned Shipped");
                case 3:
                    return Loc.Tr("PAS4U.Export.Status.3", "Scanned Arrived");
                case 4:
                    return Loc.Tr("PAS4U.Export.Status.4", "Scanned Delivered");
                default:
                    return "";
            }
        }
    }
}