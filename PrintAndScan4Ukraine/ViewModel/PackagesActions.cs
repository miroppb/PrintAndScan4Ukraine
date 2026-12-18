using CodingSeb.Localization;
using miroppb;
using Newtonsoft.Json;
using OfficeOpenXml;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Extensions;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.Services;
using ServiceStack;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Xceed.Document.NET;
using Xceed.Words.NET;

namespace PrintAndScan4Ukraine.ViewModel
{
	public partial class PackagesViewModel
	{
		private const int CacheVersion = 2;
		private static string DefaultCachePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrintAndScan4Ukraine", "packages.cache.json");

		/// <summary>Overridable for tests; defaults to the per-user AppData cache.</summary>
		internal string CachePath { get; set; } = DefaultCachePath;

		private static readonly object CacheFileLock = new();
		private static readonly SemaphoreSlim CacheWriteGate = new(1, 1);

		private bool TryLoadCache()
		{
			try
			{
				if (!File.Exists(CachePath)) return false;
				string json;
				lock (CacheFileLock)
				{
					json = File.ReadAllText(CachePath);
				}
				var cache = JsonConvert.DeserializeObject<PackageCache>(json);
				if (cache == null || cache.Version != CacheVersion || cache.Packages == null) return false;

				Packages.ReplaceAll(cache.Packages);
				_lastSyncToken = cache.SyncToken;
				if (Packages.Count > 0)
					SelectedPackage = Packages.First();

				Libmiroppb.Log($"Loaded {Packages.Count} packages from cache, token={_lastSyncToken}");
				return true;
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Failed to load package cache");
				return false;
			}
		}

		private void SaveCacheSnapshot()
		{
			string json;
			try
			{
				// Serialize on the UI thread so the background writer never races
				// with bound collections being edited.
				var cache = new PackageCache
				{
					Version = CacheVersion,
					SyncToken = _lastSyncToken,
					Packages = Packages.ToList()
				};
				json = JsonConvert.SerializeObject(cache);
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Failed to serialize package cache");
				return;
			}

			_ = Task.Run(async () =>
			{
				await CacheWriteGate.WaitAsync().ConfigureAwait(false);
				try
				{
					var dir = Path.GetDirectoryName(CachePath);
					if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
						Directory.CreateDirectory(dir);

					// Write to a temp file and swap it in atomically: a crash during
					// a write must never leave a truncated cache behind.
					var tempPath = CachePath + ".tmp";
					File.WriteAllText(tempPath, json);
					if (File.Exists(CachePath))
						File.Replace(tempPath, CachePath, CachePath + ".bak");
					else
						File.Move(tempPath, CachePath);
				}
				catch (Exception ex)
				{
					Libmiroppb.Log(ex, "Failed to save package cache");
				}
				finally
				{
					CacheWriteGate.Release();
				}
			});
		}

		public async Task<bool> LoadAsync()
		{
			try
			{
				// Progress<T> captures the UI context, so status text is marshalled
				// back to the UI thread even if the sync moves off it later.
				var progress = new Progress<string>(text => LoadingText = text);
				return await LoadCoreAsync(progress).ConfigureAwait(true);
			}
			catch (OperationCanceledException)
			{
				// The window is closing; not an error.
				return false;
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception in LoadAsync");
				_dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
				return false;
			}
		}

		private async Task<bool> LoadCoreAsync(IProgress<string>? progress = null)
		{
			// Cache first: an offline user should still see the last known packages.
			bool fromCache = TryLoadCache();

			if (!IsOnline)
				return fromCache;

			if (fromCache)
			{
				bool synced = await SyncDeltaAsync().ConfigureAwait(true);
				if (synced)
					SaveCacheSnapshot();
				return synced;
			}
			else if (string.IsNullOrEmpty(_lastSyncToken))
			{
				// Full sync (first run / no token yet). Show a loading overlay
				// only for this heavy initial download, not for later syncs.
				SpinnerVisible = Visibility.Visible;
				progress?.Report("Connecting to server...");
				try
				{
					var all = new List<Package>();
					string? cursor = null;
					string? newToken = null;
					progress?.Report("Downloading packages...");
					var stopwatch = Stopwatch.StartNew();
					do
					{
						var page = await _packageDataProvider.GetPackageChangesAsync(null, cursor, 1000, LifetimeToken).ConfigureAwait(true);
						if (!page.Success)
						{
							Libmiroppb.Log("Initial package sync failed; keeping the existing package list", Libmiroppb.LogType.Error);
							_dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
							return false;
						}
						all.AddRange(page.Packages);
						cursor = page.NextCursor;
						if (!string.IsNullOrWhiteSpace(page.ServerTime))
							newToken = page.ServerTime;
						progress?.Report($"Downloading packages... {all.Count}");
					}
					while (!string.IsNullOrWhiteSpace(cursor));

					stopwatch.Stop();
					Libmiroppb.Log($"Initial sync: {all.Count} package(s) in {stopwatch.ElapsedMilliseconds} ms");

					_lastSyncToken = newToken;
					Packages.ReplaceAll(all);
					if (all.Count > 0)
						SelectedPackage = Packages.First();

					SaveCacheSnapshot();
					return true;
				}
				finally
				{
					SpinnerVisible = Visibility.Collapsed;
				}
			}
			else
			{
				// Delta sync.
				bool synced = await SyncDeltaAsync().ConfigureAwait(true);
				if (synced)
					SaveCacheSnapshot();
				return synced;
			}
		}

		public async Task<List<Package>?> LoadByNameAsync(string SenderName, bool senderOnly = true, bool useArchive = false, bool latestPerRecipient = false, string? excludePackageId = null)
		{
			if (IsOnline)
			{
				List<Package> ListOfPackages = new List<Package>();

				var packages = await _packageDataProvider.GetByNameAsync(SenderName, senderOnly, useArchive, latestPerRecipient, excludePackageId, LifetimeToken).ConfigureAwait(true);
				if (packages != null)
					packages.ToList().ForEach(ListOfPackages.Add);

				return ListOfPackages;
			}
			return null;
		}

		public async Task ExecuteSaveAsync()
		{
			if (await Save().ConfigureAwait(true))
				_dialogs.ShowMessage($"{Loc.Tr("PAS4U.MainWindow.PackageSaved", "Package has been saved manually")}", "");
		}

		public async Task<bool> Save() => await Save(SelectedPackage).ConfigureAwait(true);

		public async Task<bool> Save(Package? package, int type = 0)
		{
			if (package == null) return false;

			// Selection changes, autosave and the Save button can all fire at the
			// same time. Serialize them so stale responses cannot clear newer edits.
			await _saveGate.WaitAsync().ConfigureAwait(true);
			try
			{
				if (CanSavePackage(package))
				{
					package.Trim();
					// Suppress PropertyChanged notifications during the background update
					// to avoid UI updates (which can reset TextBox caret) while saving.
					package.SuppressNotify = true;
					try
					{
						if (await _packageDataProvider.UpdateRecords([package], type).ConfigureAwait(true))
						{
							LastSaved = $"Last Saved: {DateTime.Now.ToShortDateString()} {DateTime.Now.ToLongTimeString()}";
							package.Modified = false;
							package.PackageIDModified = false;
							return true;
						}
					}
					finally
					{
						package.SuppressNotify = false;
					}
				}
				else if (!IsOnline)
				{
					_dialogs.ShowMessage($"{Loc.Tr("PAS4U.MainWindow.Offline", "Can't save. Make sure you have an internet connection.")}", "");
				}
				else
				{
					_dialogs.ShowMessage($"{Loc.Tr("PAS4U.MainWindow.PackageNotSaved", "Can't save. Error saving package")}", "");
				}

				return false;
			}
			finally
			{
				_saveGate.Release();
			}
		}

		public async Task SaveAllAsync()
		{
			if (!IsOnline || Packages == null) return;

			var dirty = Packages.Where(p => p.Modified || p.PackageIDModified).ToList();
			if (dirty.Count == 0) return;

			try
			{
				await _saveGate.WaitAsync().ConfigureAwait(true);
				try
				{
					if (await _packageDataProvider.UpdateRecords(dirty).ConfigureAwait(true))
					{
						LastSaved = $"Last Saved: {DateTime.Now.ToShortDateString()} {DateTime.Now.ToLongTimeString()}";
						foreach (var package in dirty)
						{
							package.Modified = false;
							package.PackageIDModified = false;
						}
					}
				}
				finally
				{
					_saveGate.Release();
				}
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception in SaveAll");
			}
		}

		public async Task<bool> UpdateRecords(List<Package> packages, int type = 0)
		{
			if (IsOnline)
				return await _packageDataProvider.UpdateRecords(packages, type).ConfigureAwait(true);
			return false;
		}

		public async Task<bool> Insert(Package package)
		{
			if (IsOnline)
				return await _packageDataProvider.InsertRecord(package).ConfigureAwait(true);
			return false;
		}

		public async Task<bool> InsertRecordStatus(List<Package_Status> package_statuses)
		{
			if (IsOnline)
				return await _packageDataProvider.InsertRecordStatus(package_statuses).ConfigureAwait(true);
			return false;
		}

		public async Task<bool> Export(IEnumerable<Package> packages, bool useArchive = false)
		{
			Libmiroppb.Log($"Starting Export");
			string? fileName = _fileService.PickSaveFile();
			if (string.IsNullOrWhiteSpace(fileName))
				return false;

			try
			{
				//Check if file selected already exists
				bool FileExists = File.Exists(fileName);
				if (FileExists)
				{
					if (!_dialogs.Confirm($"{Loc.Tr("PAS4U.ScanShippedWindow.ExportingFileAlreadyExists", "Selected file already exists. Do you want to add selected packages to it?")}", "", DialogIcon.Warning))
					{
						Libmiroppb.Log($"Selected file {fileName} exists. Not adding packages to file");
						return false;
					}
					else
						Libmiroppb.Log($"Selected file {fileName} exists. Adding packages to file");
				}
				else
					Libmiroppb.Log($"Selected file {fileName} is a new file");


				//lets get all statuses
				var statuses = await _packageDataProvider.GetAllStatuses([.. packages.Select(x => x.PackageId)], useArchive, LifetimeToken).ConfigureAwait(true);
				if (statuses == null)
				{
					_dialogs.ShowError($"{Loc.Tr("PAS4U.SearchSelectionWindow.Error", "An unexpected error occused. Please try again.")}");
					return false;
				}


                Libmiroppb.Log($"Exporting to XLSX. Filename: {fileName}");
                ExcelPackage.License.SetNonCommercialOrganization("PrintAndScan4Ukraine");

                using (var excelPack = new ExcelPackage(new FileInfo(fileName)))
				{
					List<Package_less> list = _packageDataProvider.MapPackagesAndStatusesToLess(packages.OrderBy(x => x.PackageId), statuses!);

					ExcelWorksheet? ws;
					try
					{
						ws = excelPack.Workbook.Worksheets.Add(DateTime.Now.ToShortDateString());
						ws.Cells[6, 1].LoadFromCollection(list, true, OfficeOpenXml.Table.TableStyles.Light8);
					}
					catch
					{
						ws = excelPack.Workbook.Worksheets[DateTime.Now.ToShortDateString()];
						int row = ws.Dimension.End.Row;
						ws.Cells[row + 1, 1].LoadFromCollection(list, false, OfficeOpenXml.Table.TableStyles.Light8);
					}
					ws.Cells.Style.Font.Name = "Calibri";
					ws.Cells.Style.Font.Size = 11;
                    ws.Cells.Style.VerticalAlignment = OfficeOpenXml.Style.ExcelVerticalAlignment.Top;
					ws.Cells[$"D7:D{ws.Dimension.End.Row}"].Style.WrapText = true; //Sender Address
					ws.Cells[$"G7:G{ws.Dimension.End.Row + 1}"].Style.WrapText = true; //Recipient Address
					ws.Cells[$"I7:I{ws.Dimension.End.Row + 1}"].Style.WrapText = true; //Contents
					ws.Cells[$"L7:L{ws.Dimension.End.Row + 1}"].Style.WrapText = true; //Statuses
																					   //ws.Cells[$"N2:N{ws.Dimension.End.Row + 1}"].Style.Numberformat.Format = "mm/dd/yyyy"; //we're not doing dates separately
																					   //ws.Cells[$"L2:O{ws.Dimension.End.Row + 1}"].Style.Numberformat.Format = "mm/dd/yyyy";

					ws.Cells[$"B7:B{ws.Dimension.End.Row}"].Style.HorizontalAlignment = OfficeOpenXml.Style.ExcelHorizontalAlignment.Center;
					ws.Cells[ws.Dimension.Address].AutoFitColumns();
					ws.Cells[$"L7:L{ws.Dimension.End.Row}"].AutoFitColumns(35);

					excelPack.Save();
				}

				long uploadedExportId = await _packageDataProvider.UploadExportedFile(fileName, LifetimeToken).ConfigureAwait(true);
				if (uploadedExportId < 0)
				{
					Libmiroppb.Log("Export was written locally but could not be uploaded", Libmiroppb.LogType.Error);
					_dialogs.ShowError("The file was saved locally, but uploading it failed. The packages were not removed from the list.");
					return false;
				}

				Libmiroppb.Log($"Packages exported: {JsonConvert.SerializeObject(packages.Select(x => x.Id).ToList())}");
				_dialogs.ShowMessage($"Exported to: {fileName}");
				return true;
			}
			catch (OperationCanceledException)
			{
				Libmiroppb.Log("Export cancelled");
				return false;
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception in Export");
				_dialogs.ShowError($"{Loc.Tr("PAS4U.SearchSelectionWindow.Error", "An unexpected error occused. Please try again.")}");
				return false;
			}
		}

		public event EventHandler? HistoryShown;

		/// <summary>
		/// Raised right after the Scan New window closes and a package was
		/// added, before the network save, so the view can focus Sender Name
		/// without waiting for the slow part.
		/// </summary>
		public event EventHandler? NewPackageAdded;

		private async Task ShowHistoryAsync()
		{
			if (SelectedPackage.Sender_Name == string.Empty)
				return;

			// One row per receiver keeps the History window and the response
			// small for senders that ship to the same address many times. The
			// current package is excluded before collapsing, so the newest row
			// for a receiver is never dropped after the fact.
			List<Package>? PreviousPackages = await RunWithSpinnerResultAsync(
				"Loading history...",
				() => LoadByNameAsync(
					SelectedPackage.Sender_Name!,
					latestPerRecipient: true,
					excludePackageId: SelectedPackage.PackageId)).ConfigureAwait(true);
			Libmiroppb.Log($"Showing history for package {SelectedPackage.PackageId}: {PreviousPackages?.Count ?? 0} previous package(s)");

			Package? selected = _windows.ShowHistory(
				SelectedPackage.Sender_Name!,
				PreviousPackages);

			if (selected != null)
			{
				Libmiroppb.Log($"Replacing current package {SelectedPackage.PackageId} with {selected.PackageId}");
				Package p = selected;
				SelectedPackage.Sender_Name = p.Sender_Name; //in case we do a partial search
				SelectedPackage.Sender_Address = p.Sender_Address;
				SelectedPackage.Sender_Phone = p.Sender_Phone;
                SelectedPackage.Recipient_Name = p.Recipient_Name;
				SelectedPackage.Recipient_Address = p.Recipient_Address;
				SelectedPackage.Recipient_Phone = p.Recipient_Phone;
				SelectedPackage.Recipient_Contents = p.Recipient_Contents.Count > 0 ? p.Recipient_Contents : SelectedPackage.Recipient_Contents;
				SelectedPackage.Weight = p.Weight != null ? p.Weight : SelectedPackage.Weight;
				SelectedPackage.Value = p.Value != null ? p.Value : SelectedPackage.Value;

				// Move the caret now, not after the save. Awaiting the network
				// first let the user start typing in another field and then
				// yanked focus back to the sender name when the save finished.
				HistoryShown?.Invoke(this, EventArgs.Empty);

				// Immediately save the replaced values to avoid the periodic autosave
				// later firing while the user is editing and causing caret jumps.
				// Save will clear Modified when successful.
				if (IsOnline)
					await Save(SelectedPackage).ConfigureAwait(true);
            }
		}

		private async Task ShowShipWindowAsync()
		{
			int current = SelectedPackage != null ? SelectedPackage.Id! : 0;
			Libmiroppb.Log("Opening Scan as Shipped Window");
			_windows.ShowShipped(this);
			await LoadAsync().ConfigureAwait(true);
			SelectedPackage = Packages.FirstOrDefault(x => x.Id == current)!;
		}

		private async Task ShowAddNewWindowAsync()
		{
			if (IsEditingPackageID)
			{
				AddMultipleText = Loc.Tr("PAS4U.ScanNewWindow.TopTextFind", "Scan New Barcode to Find");
				AddMultipleVisible = Visibility.Hidden;
			}
			else
			{
				AddMultipleText = Loc.Tr("PAS4U.ScanNewWindow.TopText", "Scan New Barcode to Add");
				AddMultipleVisible = Visibility.Visible;
			}
			_windows.ShowAddNew(this);
			if (WasSomethingSet)
				NewPackageAdded?.Invoke(this, EventArgs.Empty);

			if (WasSomethingSet)
			{
				await Save().ConfigureAwait(true);

				// Avoid a full reload of all packages: fetch only the package(s)
				// that were just added and append them to the in-memory list.
				var idsToCheck = barCodes.Count > 0
					? new List<string>(barCodes)
					: new List<string>();

				if (!string.IsNullOrWhiteSpace(BarCodeThatWasSet) && !idsToCheck.Contains(BarCodeThatWasSet))
					idsToCheck.Add(BarCodeThatWasSet);

				var missingIds = idsToCheck
					.Where(id => !Packages.Any(p => p.PackageId == id))
					.Distinct()
					.ToList();

				if (missingIds.Count > 0)
				{
					var fetched = await _packageDataProvider.GetPackagesAsync(missingIds, false, LifetimeToken).ConfigureAwait(true);
					foreach (var pkg in fetched ?? Enumerable.Empty<Package>())
					{
						if (!Packages.Any(p => p.PackageId == pkg.PackageId))
							Packages.Add(pkg);
					}
					SaveCacheSnapshot();
				}
			}
			if (BarCodeThatWasSet != string.Empty)
			{
				try
				{
					SelectedPackage = Packages.FirstOrDefault(x => x.PackageId == BarCodeThatWasSet)!;
                    HistoryShown?.Invoke(this, EventArgs.Empty);
                }
				catch { }
			}
			BarCode = string.Empty;
			barCodes.Clear();
			BarCodeThatWasSet = string.Empty;
			WasSomethingSet = false;
			AddMultipleVisible = Visibility.Visible;
			if (AddMultipleNew)
				ExecuteAddMultiple(); //flip it back
		}

		private async Task ShowArriveWindowAsync()
		{
			int current = SelectedPackage != null ? SelectedPackage.Id! : 0;
			Libmiroppb.Log("Opening Scan as Arrived Window");
			_windows.ShowArrived();
			await LoadAsync().ConfigureAwait(true);
			SelectedPackage = Packages.FirstOrDefault(x => x.Id == current)!;
		}

		private async Task ShowDeliverWindowAsync()
		{
			int current = SelectedPackage != null ? SelectedPackage.Id! : 0;
			Libmiroppb.Log("Opening Scan as Delivered Window");
			_windows.ShowDelivered();
			await LoadAsync().ConfigureAwait(true);
			SelectedPackage = Packages.FirstOrDefault(x => x.Id == current)!;
		}

		private void ExecuteExport()
		{
			ExportButtonEnabled = true;
			_windows.ShowReportSelection(this);
		}

		private Task ExecuteDoneAsync(object? FromWhere)
			=> DoneAsync(FromWhere);

		private Task DoneAsync(object? FromWhere)
			=> RunWithSpinnerAsync("Please wait...", () => DoneCoreAsync(FromWhere));

		private async Task DoneCoreAsync(object? FromWhere)
		{
			int status = 1;
			switch (FromWhere?.ToString())
			{
				case "Shipped":
					status = 2;
					break;
				case "Arrived":
					status = 3;
					break;
				case "Delivered":
					status = 4;
					break;
			}

			DoneButtonEnabled = false;

			CodesScanned = "Sending codes to database. Please wait...";
			Libmiroppb.Log($"Scanned As {FromWhere}: {JsonConvert.SerializeObject(barCodes)}");
			List<Package_Status> statuses = new();
			barCodes.ForEach(x => statuses.Add(new() { PackageId = x, Createdbyuser = CurrentUser.Id, CreatedDate = DateTime.Now, Status = status }));
			statuses = statuses.GroupBy(x => x.PackageId).Select(x => x.First()).ToList(); //remove duplicates

			Libmiroppb.Log("Updating statuses");
			bool statusesSaved = await InsertRecordStatus(statuses).ConfigureAwait(true);
			if (!statusesSaved)
			{
				DoneButtonEnabled = true;
				CodesScanned = $"{Loc.Tr("PAS4U.ScanShippedWindow.BarcodesScanned", "Barcodes Scanned")}: {barCodes.Count}";
				_dialogs.ShowError($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
				return;
			}
			Libmiroppb.Log("Done");

			if (status == 2)
			{
				List<Package> temp = new();
				statuses.ForEach(x => temp.Add(new Package() { PackageId = x.PackageId }));

				List<Package> packages = Packages.Where(x => barCodes.Contains(x.PackageId.ToString())).ToList(); //this will not select any packages that aren't on list

				List<string> BarcodesNotInPackages = temp.Where(t => !packages.Where(x => x.PackageId == t.PackageId).Any()).Select(package => package.PackageId.ToString()).ToList(); //Find packages that were scanned but aren't on list

				if (BarcodesNotInPackages.Count > 0)
				{
					_dialogs.ShowMessage(string.Format($"{Loc.Tr("PAS4U.ScanShippedWindow.ScannedButNotOnListText", "Following barcodes were scanned but not on list of packages:{0}{0}{1}{0}{0}The new statuses will be added to the database. " +
						"List will be saved on the desktop")}", Environment.NewLine, string.Join(", ", BarcodesNotInPackages)));
					StreamWriter w = new(Environment.GetFolderPath(Environment.SpecialFolder.Desktop) + $"\\Shipped_{DateTime.Now:MM-dd-yyyy}.txt");
					w.WriteLine($"Barcodes scanned as shipped that weren't on the list on {DateTime.Now:MM/dd/yyyy}:");
					BarcodesNotInPackages.ForEach(w.WriteLine);
					w.Close();

					if (_dialogs.Confirm("Do you want a report of the missing packages?"))
					{
						var lst = await _packageDataProvider.FindMissingPackages(BarcodesNotInPackages, LifetimeToken).ConfigureAwait(true);
						var CodesWithoutPackage = lst.Where(x => !x.InPackages).ToList();
						var CodesWithPackages = lst.Where(x => x.InPackages).ToList();
						var users = await _packageDataProvider.GetUserIDsAndNames(LifetimeToken).ConfigureAwait(true);

						using (DocX document = DocX.Create(Environment.GetFolderPath(Environment.SpecialFolder.Desktop) + $"\\MissingPackages_{DateTime.Now:MM-dd-yyyy}.docx"))
						{
							// Add a new Paragraph to the document.
							Paragraph p = document.InsertParagraph();

							// Append some text.
							p.AppendLine($"These packages don't have any record in the database: {string.Join(", ", CodesWithoutPackage.Select(x => x.Packageid))}").Font("Calibri");
							p.AppendLine();

							foreach (var item in CodesWithPackages)
							{
								//lets find the last time the package was scanned in
								List<string> Changes = new();
								if (item.Statuses != null)
								{
									item.Statuses.Reverse();
									foreach (var st in item.Statuses)
									{
										string user = st.Createdbyuser != null ? users.First(x => x.Id == st.Createdbyuser).Comment : st.Status == 1 ? "Vika" : "Vitaliy"; //Because they were the initial users. Remove after some time...
										if (st.Status == 1)
										{
											Changes.Add($"Last Scanned in by {user} on {st.CreatedDate.ToShortDateString()}");
											break; //only latest scanned in, in case there's duplicates
										}
										else if (st.Status == 2)
											Changes.Add($"Shipped by {user} on {st.CreatedDate.ToShortDateString()}");
										else if (st.Status == 3)
											Changes.Add($"Arrived by {user} on {st.CreatedDate.ToShortDateString()}");
										else
											Changes.Add($"Delivered by {user} on {st.CreatedDate.ToShortDateString()}");
									}
								}
								else
									Changes.Add("There have been no status changes, somehow"); //shouldn't happen
								Changes.Reverse();
								p.AppendLine($"{item.Packageid.ToUpper()} - {string.Join(", ", Changes)}");
								p.AppendLine();
							}
							document.Save();
						}
						_dialogs.ShowMessage($"File saved to Desktop: MissingPackages_{DateTime.Now:MM-dd-yyyy}.docx");
					}
				}

				if (packages.Any())
				{
					Libmiroppb.Log($"Starting Export as {FromWhere}");
					bool exported = await Export(packages).ConfigureAwait(true);
					Libmiroppb.Log("Done");
					if (exported && _dialogs.Confirm($"{Loc.Tr("PAS4U.ScanShippedWindow.RemoveFromListText", "Should we remove these packages from the list?")}", ""))
					{
						packages.ForEach(x => x.Removed = true);
						await UpdateRecords(packages, -2).ConfigureAwait(true);
						Libmiroppb.Log("Done");
					}
				}
			}
			else if (status == 3)
			{
				//get packages from db for all scanned barcodes
				IEnumerable<Package> packages = await _packageDataProvider.GetPackagesAsync(barCodes, true, LifetimeToken).ConfigureAwait(true);
				List<Package> packages1 = packages.ToList();
				
				//find packages that don't have records
				List<string> BarcodesNotInPackages = barCodes.Where(s => !packages.Any(p => p.PackageId == s)).ToList();

				//prompt to save the list to desktop
				if (BarcodesNotInPackages.Count > 0)
				{
					_dialogs.ShowMessage(string.Format($"{Loc.Tr("PAS4U.ScanShippedWindow.ScannedButNotOnListText", "Following barcodes were scanned but not on list of packages:{0}{0}{1}{0}{0}The new statuses will be added to the database. " +
						"List will be saved on the desktop")}", Environment.NewLine, string.Join(", ", BarcodesNotInPackages)));
					StreamWriter w = new(Environment.GetFolderPath(Environment.SpecialFolder.Desktop) + $"\\Arrived_{DateTime.Now:MM-dd-yyyy}.txt");
					w.WriteLine($"Barcodes scanned as arrived that weren't on the list on {DateTime.Now:MM/dd/yyyy}:");
					BarcodesNotInPackages.ForEach(w.WriteLine);
					w.Close();
				}
				//if barcodes > 0, export Excel
				if (packages.Any())
				{
					Libmiroppb.Log($"Starting Export as {FromWhere}");
					await Export(packages).ConfigureAwait(true);
					Libmiroppb.Log("Done");
				}
			}
			DoneButtonEnabled = true;
			barCodes.Clear();
			OnClosingRequest();
		}

		private Task ExecuteGenerateReportAsync()
			=> GenerateReportAsync();

		private async Task GenerateReportAsync()
		{
			SpinnerVisible = Visibility.Visible;
			ExportButtonEnabled = false;

			if (ReportAll)
			{
				ExportStartDate = DateTime.MinValue;
				ExportEndDate = DateTime.MaxValue;
			}

			Stopwatch stopwatch = new();
			stopwatch.Start();

			IEnumerable<Package>? PackagesFromDates = await _packageDataProvider.GetPackagesByDateAndLastStatusAsync(ExportStartDate, ExportEndDate, ReportLastStatus, LifetimeToken);

			stopwatch.Stop();
			Libmiroppb.Log($"Generating report for: {ExportStartDate}, {ExportEndDate}, {ReportLastStatus}. Ran for: {stopwatch.Elapsed}");

			if (PackagesFromDates != null)
				await Export(PackagesFromDates).ConfigureAwait(true);

			SpinnerVisible = Visibility.Collapsed;
            OnClosingRequest();
        }

		public void ExecuteRadioDateChecked(object AllOrDates)
		{
			ReportAll = AllOrDates.ToString() == "All";
		}

		public void ExecuteRadioStatusChecked(object? LastStatus)
		{
			ReportLastStatus = LastStatus?.ToString()?.ToLowerInvariant() switch
			{
				"scanned" => 1,
				"shipped" => 2,
				"arrived" => 3,
				"delivered" => 4,
				_ => ReportLastStatus
			};
		}

		private void ExecuteAddMultiple()
		{
			AddMultipleNew = !AddMultipleNew;
			if (!AddMultipleNew)
			{
				AddMultipleButton = $"{Loc.Tr("PAS4U.ScanNewWindow.Multiple", "Add Multiple")}";
				AddMultipleText = $"{Loc.Tr("PAS4U.ScanNewWindow.TopText", "Scan Barcode to Add...")}";
			}
			else
			{
				AddMultipleButton = $"{Loc.Tr("PAS4U.ScanNewWindow.Single", "Add One")}";
				AddMultipleText = $"{Loc.Tr("PAS4U.ScanNewWindow.TopTextMultiple", "Scan Multiple Barcodes to Add")}: 0";
			}
		}

		private async Task<bool> SyncDeltaAsync()
		{
			if (string.IsNullOrEmpty(_lastSyncToken)) return false;

			string? cursor = null;
			do
			{
				var page = await _packageDataProvider.GetPackageChangesAsync(_lastSyncToken, cursor, 1000, LifetimeToken).ConfigureAwait(true);
				if (!page.Success)
				{
					Libmiroppb.Log("Package delta sync failed", Libmiroppb.LogType.Error);
					return false;
				}
				_packageDataProvider.ApplyPackageChanges(Packages, SelectedPackage, page.Packages);
				cursor = page.NextCursor;
				if (!string.IsNullOrWhiteSpace(page.ServerTime))
					_lastSyncToken = page.ServerTime;
			}
			while (!string.IsNullOrWhiteSpace(cursor));

			return true;
		}

		public async Task ReloadPackagesAndUpdateIfChanged()
		{
			if (IsOnline && !EditingPreviousShipment)
			{
				bool synced;
				if (string.IsNullOrEmpty(_lastSyncToken))
				{
					synced = await LoadAsync().ConfigureAwait(true);
				}
				else
				{
					synced = await SyncDeltaAsync().ConfigureAwait(true);
					if (synced)
						SaveCacheSnapshot();
				}

				if (synced)
					LastSaved = $"Last Refreshed: {DateTime.Now.ToShortDateString()} {DateTime.Now.ToLongTimeString()}";
            }
		}

		internal async Task<bool?> VerifyIfExists(string barCode)
		{
			if (IsOnline)
				return await _packageDataProvider.VerifyIfExists(barCode, LifetimeToken).ConfigureAwait(true);
			else
				return null;
		}

		public void PreviewKeyDownEvent(object sender, System.Windows.Input.KeyEventArgs e)
		{
			if (e.Key == Key.Enter)
			{
				barCodes.Add(BarCode.Replace("\0", ""));
				BarCode = string.Empty;
				e.Handled = true;
				CodesScanned = $"{Loc.Tr("PAS4U.ScanShippedWindow.BarcodesScanned", "Barcodes Scanned")}: {barCodes.Count}";
			}
			BarCode += ToChar(e.Key).ToString().Replace("\0", "");
		}

		public async Task NewPreviewKeyDownAsync(object sender, System.Windows.Input.KeyEventArgs e)
		{
			if (AddMultipleNew && IsOnline && e.Key == Key.Enter)
			{
				BarCode += ",";
				string latestBarcode = BarCode.Split(',').ToList().SkipLast(1).Last();
				if (latestBarcode != string.Empty)
				{
					await RunWithSpinnerAsync("Checking barcode...", () => ValidateAndInsertBarcode(latestBarcode)).ConfigureAwait(true);
					if (!string.IsNullOrEmpty(BarCodeThatWasSet))
						barCodes.Add(latestBarcode);
					AddMultipleText = $"{Loc.Tr("PAS4U.ScanNewWindow.TopTextMultiple", "Scan Multiple Barcodes to Add")}: {barCodes.Count}";
				}
				if (BarCode.Length > 1 && BarCode[^2..] == ",,")
				{
					//we're done
					BarCode = string.Empty;
					e.Handled = true;
					ExecuteAddMultiple(); //set it back
					OnClosingRequest();
				}
			}
			else if (e.Key == Key.Enter)
			{
				BarCode = BarCode.Replace("\0", "").Trim();
				if (BarCode != string.Empty) //make sure that the barcode is an actual alphanumeric string
				{
					await RunWithSpinnerAsync("Checking barcode...", () => ValidateAndInsertBarcode(BarCode)).ConfigureAwait(true);
				}

				BarCode = string.Empty;
				e.Handled = true;
				OnClosingRequest();
			}
			if (e.Key == Key.Back && BarCode.Length > 0 && BarCode.Substring(BarCode.Length - 1, 1) != ",") //if the last character isn't a comma (enter was pressed and barcode has been saved)
				BarCode = BarCode[..^1];
			BarCode += ToChar(e.Key).ToString().Replace("\0", "");
			AddMultipleVisible = Visibility.Collapsed;
		}

		private async Task ValidateAndInsertBarcode(string _barcode)
		{
			// Normalize before comparing with the in-memory list or sending it to the API.
			_barcode = _barcode.Trim().ToLowerInvariant();

			if (APIPackageDataProvider.IsValidPackageId(_barcode))
			{
				if (Packages.FirstOrDefault(x => x.PackageId == _barcode) == null)
				{
					bool? DoubleCheck = await VerifyIfExists(_barcode).ConfigureAwait(true);
					if (DoubleCheck == null) { _dialogs.ShowError(Loc.Tr("PAS4U.MainWindow.Offline", "You're Offline")); }
					else if (DoubleCheck.Value)
					{
						WasSomethingSet = false;
						Libmiroppb.Log("Package Already Exists: " + _barcode);
						if (!IsEditingPackageID)
							_dialogs.ShowMessage(Loc.Tr("PAS4U.ScanNewWindow.AlreadyExistsText", "Package already exists"));
						BarCodeThatWasSet = _barcode;
					}
					else
					{
						if (!IsEditingPackageID | (IsEditingPackageID && _dialogs.Confirm(Loc.Tr("PAS4U.ScanNewWindow.NewWhileEditing", "You're in the process of editing barcodes, and are about to add a new barcode"),
							"Are you sure?", DialogIcon.Question)))
						{
							var inserted = await Insert(new()
							{
								PackageId = _barcode
							}).ConfigureAwait(true);

							if (!inserted)
							{
								WasSomethingSet = false;
								BarCodeThatWasSet = string.Empty;
								_dialogs.ShowError(Loc.Tr("PAS4U.MainWindow.PackageNotSaved", "Can't save. Error saving package"));
								return;
							}

							var insertedstatus = await InsertRecordStatus(
                            [
                                new() {
									PackageId = _barcode, Createdbyuser = CurrentUser.Id, CreatedDate = DateTime.Now, Status = 1
								}
							]).ConfigureAwait(true);
							WasSomethingSet = true;
							BarCodeThatWasSet = _barcode;
							if (!insertedstatus)
							{
								Libmiroppb.Log($"Package {_barcode} was inserted, but its initial status could not be saved", Libmiroppb.LogType.Error);
								_dialogs.ShowError("The package was added, but its initial status could not be saved.");
							}
						}
					}
				}
				else
				{
					WasSomethingSet = false;
					Libmiroppb.Log("Package Already Exists: " + _barcode);
					if (!IsEditingPackageID)
						_dialogs.ShowMessage(Loc.Tr("PAS4U.ScanNewWindow.AlreadyExistsText", "Package already exists"));
					BarCodeThatWasSet = _barcode;
				}
			}
			else
			{
				WasSomethingSet = false;
				Libmiroppb.Log("Wrong Format: " + _barcode);
				string WrongText = string.Format(Loc.Tr("PAS4U.ScanNewWindow.WrongFormatText", "Package number not in correct format\n\nNumber: {0}"), _barcode);
				_dialogs.ShowError(WrongText);
				BarCodeThatWasSet = string.Empty;
			}
		}

		private void ExecuteEditPackageID()
		{
			IsEditingPackageID = !IsEditingPackageID;
			SelectedPackage.IsPackageBeingEdited = !SelectedPackage.IsPackageBeingEdited;
			SelectedPackage.OriginalPackageId = SelectedPackage.PackageId;
		}

		private void ExecuteShowSearch()
		{
			// Closing the search window without picking anything returns null,
			// so the previous selection can never be re-applied.
			string? selected = _windows.ShowSearchSelection(Packages.Select(x => x.PackageId).ToList());
			if (!string.IsNullOrEmpty(selected))
			{
				Libmiroppb.Log($"{selected} has been selected");
				var temp = Packages.FirstOrDefault(x => x.PackageId == selected);
				if (temp != null)
					SelectedPackage = temp;
				else
					_dialogs.ShowMessage(Loc.Tr($"PAS4U.SearchSelectionWindow.PackageNotOnList", "This package isn't on the list"), "Selected package isn't on the list, and can't be displayed");
			}
		}

		private void ExecuteCheckUpdate()
		{
			_updateService.CheckForUpdates();
		}

		/// <summary>Only shown when the application was started with Shift held.</summary>
		public bool ShowRedownloadUpdate => _startupOptions.ShowSupportMenu;

		private void ExecuteRedownloadUpdate()
		{
			_updateService.RedownloadCurrentUpdate();
		}

        private void ExecuteClearSearch()
        {
            SearchQuery = string.Empty;
        }

        private void ExecuteShowFindRepeatingRecipients()
        {
            _windows.ShowFindRepeatingRecipients(_packageDataProvider);
        }

		private void ExecuteShowEditPreviousShipment()
		{
			_windows.ShowEditPreviousShipment(this, _packageDataProvider);
			CompletePreviousCommand.RaiseCanExecuteChanged();
			RaisePropertyChanged("EditingPreviousShipment");
        }

		private Task ExecuteCompletePreviousAsync()
			=> CompletePreviousAsync();

		private async Task CompletePreviousAsync()
		{
			if (!_dialogs.AskOkCancel("Are you done with this shipment? This will clear the previous list of packages and load the current shipment. Make sure you have exported any work you want to keep before proceeding.", "Complete Previous Shipment"))
                return;
			Libmiroppb.Log("Completing previous shipment");
            if (_dialogs.AskOkCancel("Do you want to re-export this shipment to an Excel file?", "Complete Previous Shipment"))
            {
				Libmiroppb.Log("Exporting previous shipment before completing");
                if (!await Export(Packages).ConfigureAwait(true))
                    return; // keep the previous shipment open if the export was canceled or failed
            }
            EditingPreviousShipment = false;
			await LoadAsync().ConfigureAwait(true);
            CompletePreviousCommand.RaiseCanExecuteChanged();
            RaisePropertyChanged("EditingPreviousShipment");
        }

		private void ExecuteShowVerifyPackages()
		{
            _windows.ShowVerifyPackages(this);
        }
    }
}
