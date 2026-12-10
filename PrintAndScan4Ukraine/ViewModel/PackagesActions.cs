using AutoUpdaterDotNET;
using CodingSeb.Localization;
using miroppb;
using Newtonsoft.Json;
using OfficeOpenXml;
using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Extensions;
using PrintAndScan4Ukraine.Model;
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
using System.Windows.Forms;
using System.Windows.Input;
using Xceed.Document.NET;
using Xceed.Words.NET;

namespace PrintAndScan4Ukraine.ViewModel
{
	public partial class PackagesViewModel : INotifyPropertyChanged
	{
		private const int CacheVersion = 1;		private static string CachePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrintAndScan4Ukraine", "packages.cache.json");

		private static readonly object CacheFileLock = new();
		private static readonly SemaphoreSlim CacheWriteGate = new(1, 1);

		private async Task RunSafeAsync(Func<Task> action, string context)
		{
			try
			{
				await action().ConfigureAwait(true);
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, context);
				DoneButtonEnabled = true;
				SpinnerVisible = Visibility.Collapsed;
				System.Windows.MessageBox.Show($"{Loc.Tr("PAS4U.SearchSelectionWindow.Error", "An unexpected error occused. Please try again.")}");
			}
		}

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
				return await LoadCoreAsync().ConfigureAwait(true);
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception in LoadAsync");
				System.Windows.MessageBox.Show($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
				return false;
			}
		}

		private async Task<bool> LoadCoreAsync()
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
				LoadingText = "Connecting to server...";
				try
				{
					var all = new List<Package>();
					string? cursor = null;
					string? newToken = null;
					LoadingText = "Downloading packages...";
					do
					{
						var page = await _packageDataProvider.GetPackageChangesAsync(null, cursor, 1000).ConfigureAwait(true);
						if (!page.Success)
						{
							Libmiroppb.Log("Initial package sync failed; keeping the existing package list", Libmiroppb.LogType.Error);
							System.Windows.MessageBox.Show($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
							return false;
						}
						all.AddRange(page.Packages);
						cursor = page.NextCursor;
						if (!string.IsNullOrWhiteSpace(page.ServerTime))
							newToken = page.ServerTime;
					}
					while (!string.IsNullOrWhiteSpace(cursor));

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

		public async Task<List<Package>?> LoadByNameAsync(string SenderName, bool senderOnly = true, bool useArchive = false)
		{
			if (IsOnline)
			{
				List<Package> ListOfPackages = new List<Package>();

				var packages = await _packageDataProvider.GetByNameAsync(SenderName, senderOnly, useArchive).ConfigureAwait(true);
				if (packages != null)
					packages.ToList().ForEach(ListOfPackages.Add);

				return ListOfPackages;
			}
			return null;
		}

		public async void ExecuteSave()
		{
			if (await Save().ConfigureAwait(true))
				System.Windows.MessageBox.Show($"{Loc.Tr("PAS4U.MainWindow.PackageSaved", "Package has been saved manually")}", "");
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
					System.Windows.MessageBox.Show($"{Loc.Tr("PAS4U.MainWindow.Offline", "Can't save. Make sure you have an internet connection.")}", "");
				}
				else
				{
					System.Windows.MessageBox.Show($"{Loc.Tr("PAS4U.MainWindow.PackageNotSaved", "Can't save. Error saving package")}", "");
				}

				return false;
			}
			finally
			{
				_saveGate.Release();
			}
		}

		public async void SaveAll()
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
			SaveFileDialog sfd = new()
			{
				Filter = "Excel File|*.xlsx"
			};
			if (sfd.ShowDialog() != DialogResult.OK)
				return false;

			try
			{
				//Check if file selected already exists
				bool FileExists = File.Exists(sfd.FileName);
				if (FileExists)
				{
					if (System.Windows.Forms.MessageBox.Show($"{Loc.Tr("PAS4U.ScanShippedWindow.ExportingFileAlreadyExists", "Selected file already exists. Do you want to add selected packages to it?")}", "",
					MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No)
					{
						Libmiroppb.Log($"Selected file {sfd.FileName} exists. Not adding packages to file");
						return false;
					}
					else
						Libmiroppb.Log($"Selected file {sfd.FileName} exists. Adding packages to file");
				}
				else
					Libmiroppb.Log($"Selected file {sfd.FileName} is a new file");


				//lets get all statuses
				var statuses = await _packageDataProvider.GetAllStatuses([.. packages.Select(x => x.PackageId)], useArchive).ConfigureAwait(true);
				if (statuses == null)
				{
					System.Windows.MessageBox.Show($"{Loc.Tr("PAS4U.SearchSelectionWindow.Error", "An unexpected error occused. Please try again.")}");
					return false;
				}


                Libmiroppb.Log($"Exporting to XLSX. Filename: {sfd.FileName}");
                ExcelPackage.License.SetNonCommercialOrganization("PrintAndScan4Ukraine");

                using (var excelPack = new ExcelPackage(new FileInfo(sfd.FileName)))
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

				long uploadedExportId = await _packageDataProvider.UploadExportedFile(sfd.FileName).ConfigureAwait(true);
				if (uploadedExportId < 0)
				{
					Libmiroppb.Log("Export was written locally but could not be uploaded", Libmiroppb.LogType.Error);
					System.Windows.MessageBox.Show("The file was saved locally, but uploading it failed. The packages were not removed from the list.");
					return false;
				}

				Libmiroppb.Log($"Packages exported: {JsonConvert.SerializeObject(packages.Select(x => x.Id).ToList())}");
				System.Windows.MessageBox.Show($"Exported to: {sfd.FileName}");
				return true;
			}
			catch (Exception ex)
			{
				Libmiroppb.Log(ex, "Exception in Export");
				System.Windows.MessageBox.Show($"{Loc.Tr("PAS4U.SearchSelectionWindow.Error", "An unexpected error occused. Please try again.")}");
				return false;
			}
		}

		public event EventHandler? HistoryShown;

		private async void ShowHistory()
		{
			if (SelectedPackage.Sender_Name == string.Empty)
				return;
			List<Package>? PreviousPackages = await LoadByNameAsync(SelectedPackage.Sender_Name!).ConfigureAwait(true);
			HistoryWindow historyWindow = new(SelectedPackage.Sender_Name!, PreviousPackages?.Where(x => x.PackageId != SelectedPackage.PackageId).ToList());
			Libmiroppb.Log($"Showing history for package {SelectedPackage.PackageId}: {PreviousPackages?.Count ?? 0} previous package(s)");
			historyWindow.ShowDialog();

			if (historyWindow.DoubleClicked && historyWindow.SelectedPackageToUse != null)
			{
				Libmiroppb.Log($"Replacing current package {SelectedPackage.PackageId} with {historyWindow.SelectedPackageToUse.PackageId}");
				Package p = historyWindow.SelectedPackageToUse;
				SelectedPackage.Sender_Name = p.Sender_Name; //in case we do a partial search
				SelectedPackage.Sender_Address = p.Sender_Address;
				SelectedPackage.Sender_Phone = p.Sender_Phone;
                SelectedPackage.Recipient_Name = p.Recipient_Name;
				SelectedPackage.Recipient_Address = p.Recipient_Address;
				SelectedPackage.Recipient_Phone = p.Recipient_Phone;
				SelectedPackage.Recipient_Contents = p.Recipient_Contents.Count > 0 ? p.Recipient_Contents : SelectedPackage.Recipient_Contents;
				SelectedPackage.Weight = p.Weight != null ? p.Weight : SelectedPackage.Weight;
				SelectedPackage.Value = p.Value != null ? p.Value : SelectedPackage.Value;

				// Immediately save the replaced values to avoid the periodic autosave
				// later firing while the user is editing and causing caret jumps.
				// Save will clear Modified when successful.
				try
				{
					if (IsOnline)
					{
						// Fire-and-forget but observe exceptions
						var _ = Save(SelectedPackage);
					}
				}
				catch { }

				HistoryShown?.Invoke(this, EventArgs.Empty);
            }
		}

		private async void ShowShipWindow()
		{
			int current = SelectedPackage != null ? SelectedPackage.Id! : 0;
			MarkAsShippedWindow shippedWindow = new(this);
			Libmiroppb.Log("Opening Scan as Shipped Window");
			shippedWindow.ShowDialog();
			await LoadAsync().ConfigureAwait(true);
			SelectedPackage = Packages.FirstOrDefault(x => x.Id == current)!;
		}

		private async void ShowAddNewWindow()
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
			ScanNewWindow scanNewWindow = new(this);
			scanNewWindow.ShowDialog();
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
					var fetched = await _packageDataProvider.GetPackagesAsync(missingIds, false).ConfigureAwait(true);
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

		private async void ShowArriveWindow()
		{
			int current = SelectedPackage != null ? SelectedPackage.Id! : 0;
			MarkAsArrivedWindow arrivedWindow = new(CurrentUser);
			Libmiroppb.Log("Opening Scan as Arrived Window");
			arrivedWindow.ShowDialog();
			await LoadAsync().ConfigureAwait(true);
			SelectedPackage = Packages.FirstOrDefault(x => x.Id == current)!;
		}

		private async void ShowDeliverWindow()
		{
			int current = SelectedPackage != null ? SelectedPackage.Id! : 0;
			MarkAsDeliveredWindow deliveredWindow = new(CurrentUser);
			Libmiroppb.Log("Opening Scan as Delivered Window");
			deliveredWindow.ShowDialog();
			await LoadAsync().ConfigureAwait(true);
			SelectedPackage = Packages.FirstOrDefault(x => x.Id == current)!;
		}

		private void ExecuteExport()
		{
			ExportButtonEnabled = true;
			ReportSelection win = new(this);
			win.ShowDialog();
		}

		private async void ExecuteDoneCommand(object FromWhere)
			=> await RunSafeAsync(() => DoneAsync(FromWhere), nameof(ExecuteDoneCommand));

		private async Task DoneAsync(object FromWhere)
		{
			int status = 1;
			switch (FromWhere.ToString())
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
				System.Windows.MessageBox.Show($"{Loc.Tr("PAS4U.MainWindow.Offline", "There is no connection")}");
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
					System.Windows.MessageBox.Show(string.Format($"{Loc.Tr("PAS4U.ScanShippedWindow.ScannedButNotOnListText", "Following barcodes were scanned but not on list of packages:{0}{0}{1}{0}{0}The new statuses will be added to the database. " +
						"List will be saved on the desktop")}", Environment.NewLine, string.Join(", ", BarcodesNotInPackages)));
					StreamWriter w = new(Environment.GetFolderPath(Environment.SpecialFolder.Desktop) + $"\\Shipped_{DateTime.Now:MM-dd-yyyy}.txt");
					w.WriteLine($"Barcodes scanned as shipped that weren't on the list on {DateTime.Now:MM/dd/yyyy}:");
					BarcodesNotInPackages.ForEach(w.WriteLine);
					w.Close();

					if (System.Windows.Forms.MessageBox.Show("Do you want a report of the missing packages?", "", MessageBoxButtons.YesNo) == DialogResult.Yes)
					{
						var lst = await _packageDataProvider.FindMissingPackages(BarcodesNotInPackages).ConfigureAwait(true);
						var CodesWithoutPackage = lst.Where(x => !x.InPackages).ToList();
						var CodesWithPackages = lst.Where(x => x.InPackages).ToList();
						var users = await _packageDataProvider.GetUserIDsAndNames().ConfigureAwait(true);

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
						System.Windows.Forms.MessageBox.Show($"File saved to Desktop: MissingPackages_{DateTime.Now:MM-dd-yyyy}.docx");
					}
				}

				if (packages.Any())
				{
					Libmiroppb.Log($"Starting Export as {FromWhere}");
					bool exported = await Export(packages).ConfigureAwait(true);
					Libmiroppb.Log("Done");
					if (exported && System.Windows.MessageBox.Show($"{Loc.Tr("PAS4U.ScanShippedWindow.RemoveFromListText", "Should we remove these packages from the list?")}", "", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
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
				IEnumerable<Package> packages = await _packageDataProvider.GetPackagesAsync(barCodes, true).ConfigureAwait(true);
				List<Package> packages1 = packages.ToList();
				
				//find packages that don't have records
				List<string> BarcodesNotInPackages = barCodes.Where(s => !packages.Any(p => p.PackageId == s)).ToList();

				//prompt to save the list to desktop
				if (BarcodesNotInPackages.Count > 0)
				{
					System.Windows.MessageBox.Show(string.Format($"{Loc.Tr("PAS4U.ScanShippedWindow.ScannedButNotOnListText", "Following barcodes were scanned but not on list of packages:{0}{0}{1}{0}{0}The new statuses will be added to the database. " +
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

		public async void ExecuteGenerateReport()
			=> await RunSafeAsync(GenerateReportAsync, nameof(ExecuteGenerateReport));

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

			IEnumerable<Package>? PackagesFromDates = await _packageDataProvider.GetPackagesByDateAndLastStatusAsync(ExportStartDate, ExportEndDate, ReportLastStatus);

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
				var page = await _packageDataProvider.GetPackageChangesAsync(_lastSyncToken, cursor, 1000).ConfigureAwait(true);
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
				return await _packageDataProvider.VerifyIfExists(barCode).ConfigureAwait(true);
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

		public async void NewPreviewKeyDownEvent(object sender, System.Windows.Input.KeyEventArgs e)
		{
			if (AddMultipleNew && IsOnline && e.Key == Key.Enter)
			{
				BarCode += ",";
				string latestBarcode = BarCode.Split(',').ToList().SkipLast(1).Last();
				if (latestBarcode != string.Empty)
				{
					await ValidateAndInsertBarcode(latestBarcode).ConfigureAwait(true);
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
					await ValidateAndInsertBarcode(BarCode).ConfigureAwait(true);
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
					if (DoubleCheck == null) { System.Windows.MessageBox.Show(Loc.Tr("PAS4U.MainWindow.Offline", "You're Offline")); }
					else if (DoubleCheck.Value)
					{
						WasSomethingSet = false;
						Libmiroppb.Log("Package Already Exists: " + _barcode);
						if (!IsEditingPackageID)
							System.Windows.MessageBox.Show(Loc.Tr("PAS4U.ScanNewWindow.AlreadyExistsText", "Package already exists"));
						BarCodeThatWasSet = _barcode;
					}
					else
					{
						if (!IsEditingPackageID | (IsEditingPackageID && System.Windows.MessageBox.Show(Loc.Tr("PAS4U.ScanNewWindow.NewWhileEditing", "You're in the process of editing barcodes, and are about to add a new barcode"),
							"Are you sure?", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes))
						{
							var inserted = await Insert(new()
							{
								PackageId = _barcode,
								Contents = JsonConvert.SerializeObject(new List<Contents>() { })
							}).ConfigureAwait(true);

							if (!inserted)
							{
								WasSomethingSet = false;
								BarCodeThatWasSet = string.Empty;
								System.Windows.MessageBox.Show(Loc.Tr("PAS4U.MainWindow.PackageNotSaved", "Can't save. Error saving package"));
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
								System.Windows.MessageBox.Show("The package was added, but its initial status could not be saved.");
							}
						}
					}
				}
				else
				{
					WasSomethingSet = false;
					Libmiroppb.Log("Package Already Exists: " + _barcode);
					if (!IsEditingPackageID)
						System.Windows.MessageBox.Show(Loc.Tr("PAS4U.ScanNewWindow.AlreadyExistsText", "Package already exists"));
					BarCodeThatWasSet = _barcode;
				}
			}
			else
			{
				WasSomethingSet = false;
				Libmiroppb.Log("Wrong Format: " + _barcode);
				string WrongText = string.Format(Loc.Tr("PAS4U.ScanNewWindow.WrongFormatText", "Package number not in correct format\n\nNumber: {0}"), _barcode);
				System.Windows.MessageBox.Show(WrongText);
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
			SearchSelectionWindow searchSelection = new();
			searchSelection._viewmodel.PackagesOnList = [.. Packages.Select(x => x.PackageId)];
			// Clear the previous selection, otherwise closing the search window
			// without picking anything would re-select the last package.
			SearchSelectedPackage = string.Empty;
			searchSelection.ShowDialog();
			if (SearchSelectedPackage != string.Empty)
			{
				Libmiroppb.Log($"{SearchSelectedPackage} has been selected");
				var temp = Packages.FirstOrDefault(x => x.PackageId == SearchSelectedPackage);
				if (temp != null)
					SelectedPackage = temp;
				else
					System.Windows.MessageBox.Show(Loc.Tr($"PAS4U.SearchSelectionWindow.PackageNotOnList", "This package isn't on the list"), "Selected package isn't on the list, and can't be displayed");
			}
		}

		public static string SearchSelectedPackage = string.Empty;

		private void ExecuteCheckUpdate()
		{
			AutoUpdater.Start(AppSettingsManager.UpdateUrl);
		}

        private void ExecuteClearSearch()
        {
            SearchQuery = string.Empty;
        }

        private void ExecuteShowFindRepeatingRecipients()
        {
            FindRepeatingRecipientsWindow win = new(_packageDataProvider);
            win.ShowDialog();
        }

		private void ExecuteShowEditPreviousShipment()
		{
			EditPreviousShipmentWindow shipmentWindow = new(this, _packageDataProvider);
			shipmentWindow.ShowDialog();
			CompletePreviousCommand.RaiseCanExecuteChanged();
			RaisePropertyChanged("EditingPreviousShipment");
        }

		private async void ExecuteCompletePrevious()
			=> await RunSafeAsync(CompletePreviousAsync, nameof(ExecuteCompletePrevious));

		private async Task CompletePreviousAsync()
		{
			if (System.Windows.MessageBox.Show("Are you done with this shipment? This will clear the previous list of packages and load the current shipment. Make sure you have exported any work you want to keep before proceeding.", "Complete Previous Shipment", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                return;
			Libmiroppb.Log("Completing previous shipment");
            if (System.Windows.MessageBox.Show("Do you want to re-export this shipment to an Excel file?", "Complete Previous Shipment", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK)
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
            VerifyScanWindow2 verifyScanWindow = new(this);
			verifyScanWindow.ShowDialog();
        }
    }
}
