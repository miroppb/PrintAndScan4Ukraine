using Moq;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.Services;
using System.Collections.ObjectModel;
using System.Net;
using System.Net.Http;
using System.Text;

namespace PrintAndScan4Ukraine.Data.Tests
{
    [TestClass]
    public class APIPackageDataProviderTests
    {
        private sealed record CapturedRequest(HttpMethod Method, Uri? Uri, string? Body);

        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

            public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
            {
                _responder = responder;
            }

            public List<CapturedRequest> Requests { get; } = [];

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string? body = request.Content == null
                    ? null
                    : await request.Content.ReadAsStringAsync(cancellationToken);
                Requests.Add(new CapturedRequest(request.Method, request.RequestUri, body));
                return await _responder(request, cancellationToken);
            }
        }

        private sealed class StubApiService : IApiService
        {
            public HttpClient Client { get; }

            public StubApiService(HttpMessageHandler handler)
            {
                Client = new HttpClient(handler)
                {
                    BaseAddress = new Uri("https://pas4u.test/")
                };
            }
        }

        private static (APIPackageDataProvider Provider, StubHandler Handler) CreateProvider(
            Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        {
            var handler = new StubHandler(responder);
            return (new APIPackageDataProvider(new StubApiService(handler)), handler);
        }

        private static Task<HttpResponseMessage> JsonResponse(string json, HttpStatusCode statusCode = HttpStatusCode.OK)
            => Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });

        [TestMethod]
        public async Task FindMissingPackages_ParsesResponse()
        {
            var (provider, handler) = CreateProvider((_, _) => JsonResponse(
                """[{"packageid":"cv1","inpackages":true},{"packageid":"cv2","inpackages":false}]"""));

            var result = (await provider.FindMissingPackages(["cv1", "cv2"])).ToList();

            Assert.AreEqual(2, result.Count);
            Assert.IsTrue(result[0].InPackages);
            Assert.IsFalse(result[1].InPackages);
            Assert.AreEqual("/find-missing-packages", handler.Requests.Single().Uri!.AbsolutePath);
        }

        [TestMethod]
        public async Task GetPackageAsync_HydratesRecipientContents()
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse(
                """[{"id":1,"packageid":"cv123456789us","contents":"[{\"Name\":\"Shoes\",\"Amount\":2}]"}]"""));

            var result = (await provider.GetPackageAsync("cv123456789us", false)).Single();

            Assert.AreEqual(1, result.Recipient_Contents.Count);
            Assert.AreEqual("Shoes", result.Recipient_Contents[0].Name);
            Assert.AreEqual(2, result.Recipient_Contents[0].Amount);
        }

        [TestMethod]
        public async Task GetPackageChangesAsync_ParsesPage()
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse(
                """{"packages":[{"id":1,"packageid":"cv1","contents":"[{\"Name\":\"Hat\",\"Amount\":1}]"}],"nextCursor":"abc","serverTime":"2026-01-01 10:00:00"}"""));

            var page = await provider.GetPackageChangesAsync(null, null, 100);

            Assert.IsTrue(page.Success);
            Assert.AreEqual(1, page.Packages.Count);
            Assert.AreEqual("Hat", page.Packages[0].Recipient_Contents[0].Name);
            Assert.AreEqual("abc", page.NextCursor);
            Assert.AreEqual("2026-01-01 10:00:00", page.ServerTime);
        }

        [TestMethod]
        public async Task GetPackageChangesAsync_OnServerError_ReturnsUnsuccessfulPage()
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse("{}", HttpStatusCode.InternalServerError));

            var page = await provider.GetPackageChangesAsync(null, null, 100);

            Assert.IsFalse(page.Success);
            Assert.AreEqual(0, page.Packages.Count);
        }

        [TestMethod]
        public async Task GetServerDate_ParsesServerTime()
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse("""{"server_time":"2026-01-02 03:04:05"}"""));

            var result = await provider.GetServerDate();

            Assert.AreEqual(new DateTime(2026, 1, 2, 3, 4, 5), result);
        }

        [TestMethod]
        public async Task GetServerDate_OnNetworkFailure_ReturnsLocalFallback()
        {
            var (provider, _) = CreateProvider((_, _) => throw new HttpRequestException("offline"));

            var before = DateTime.Now.AddSeconds(-1);
            var result = await provider.GetServerDate();

            Assert.IsTrue(result >= before);
        }

        [TestMethod]
        [DataRow("""{"exists":true}""", true)]
        [DataRow("""{"exists":false}""", false)]
        public async Task VerifyIfExists_ParsesResponse(string json, bool expected)
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse(json));

            Assert.AreEqual(expected, await provider.VerifyIfExists("cv1"));
        }

        [TestMethod]
        public async Task InsertRecord_ReturnsFalse_OnServerError()
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse("{}", HttpStatusCode.InternalServerError));

            Assert.IsFalse(await provider.InsertRecord(new Package { PackageId = "cv1" }));
        }

        [TestMethod]
        public async Task InsertRecordStatus_ReturnsFalse_OnServerError()
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse("{}", HttpStatusCode.InternalServerError));

            Assert.IsFalse(await provider.InsertRecordStatus(
                [new Package_Status { PackageId = "cv1", Createdbyuser = 1, CreatedDate = DateTime.Now, Status = 1 }]));
        }

        [TestMethod]
        public void ApplyPackageChanges_PreservesLocalEditState()
        {
            var existing = new Package
            {
                Id = 1,
                PackageId = "cv1",
                TrackChanges = true
            };
            existing.Sender_Name = "Old";
            existing.NewPackageId = "cv9";
            var packages = new ObservableCollection<Package> { existing };
            var changed = new Package
            {
                Id = 1,
                PackageId = "cv1",
                Sender_Name = "New"
            };
            var (provider, _) = CreateProvider((_, _) => JsonResponse("{}"));

            provider.ApplyPackageChanges(packages, null, [changed]);

            Assert.AreEqual("New", existing.Sender_Name);
            Assert.IsTrue(existing.Modified, "A server refresh must not clear unsaved local edits.");
            Assert.AreEqual("cv9", existing.NewPackageId);
        }

        [TestMethod]
        public void ApplyPackageChanges_RemovesNonSelectedRemovedPackage()
        {
            var existing = new Package { Id = 1, PackageId = "cv1" };
            var packages = new ObservableCollection<Package> { existing };
            var (provider, _) = CreateProvider((_, _) => JsonResponse("{}"));

            provider.ApplyPackageChanges(packages, null, [new Package { Id = 1, PackageId = "cv1", Removed = true }]);

            Assert.AreEqual(0, packages.Count);
        }

        [TestMethod]
        public void MapPackagesAndStatusesToLess_JoinsContents()
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse("{}"));
            var package = new Package
            {
                PackageId = "cv1",
                Recipient_Contents = [new Contents { Name = "Shoes", Amount = 2 }]
            };

            var result = provider.MapPackagesAndStatusesToLess([package], []).Single();

            StringAssert.Contains(result.Contents, "Shoes: 2");
        }

        [TestMethod]
        public async Task GetPackagesByDateAndLastStatusAsync_HydratesContents()
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse(
                """[{"id":1,"packageid":"cv1","contents":"[{\"Name\":\"Shoes\",\"Amount\":3}]"}]"""));

            var result = (await provider.GetPackagesByDateAndLastStatusAsync(DateTime.Now.AddDays(-1), DateTime.Now, 1))!.Single();

            Assert.AreEqual(1, result.Recipient_Contents.Count);
            Assert.AreEqual("Shoes", result.Recipient_Contents[0].Name);
        }

        [TestMethod]
        public async Task GetServerDateUtc_UsesUtcField()
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse(
                """{"server_time":"2026-06-01T12:00:00","server_time_utc":"2026-06-01T10:00:00+00:00"}"""));

            var result = await provider.GetServerDateUtc();

            Assert.AreEqual(new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero), result);
        }

        [TestMethod]
        public async Task GetServerDateUtc_FallsBackToLocalField()
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse(
                """{"server_time":"2026-06-01T12:00:00"}"""));

            var result = await provider.GetServerDateUtc();

            Assert.AreEqual(12, result.Hour);
        }

        [TestMethod]
        [DataRow("cv123456789us", true)]
        [DataRow("CV123456789US", true)]
        [DataRow(" cv123456789us ", true)]
        [DataRow("cv1234567us", true)]
        [DataRow("cv123456us", false)]
        [DataRow("cv1234567890us", false)]
        [DataRow("test123", false)]
        [DataRow("", false)]
        [DataRow(null, false)]
        public void IsValidPackageId_ValidatesFormat(string? id, bool expected)
        {
            Assert.AreEqual(expected, APIPackageDataProvider.IsValidPackageId(id));
        }

        [TestMethod]
        public void ApplyPackageChanges_SelectedRemovedPackage_IsMarkedButKept()
        {
            var selected = new Package { Id = 1, PackageId = "cv1" };
            var packages = new ObservableCollection<Package> { selected };
            var (provider, _) = CreateProvider((_, _) => JsonResponse("{}"));

            provider.ApplyPackageChanges(packages, selected, [new Package { Id = 1, PackageId = "cv1", Removed = true }]);

            Assert.AreEqual(1, packages.Count);
            Assert.IsTrue(selected.Removed);
        }

        private static PrintAndScan4Ukraine.ViewModel.PackagesViewModel CreateViewModel(
            IPackageDataProvider provider,
            StartupOptions? startupOptions = null,
            IWindowService? windowService = null)
        {
            var userContext = new UserContext();
            userContext.Set(new Users());
            return new PrintAndScan4Ukraine.ViewModel.PackagesViewModel(
                provider,
                userContext,
                NullDialogService.Instance,
                windowService ?? new Moq.Mock<IWindowService>().Object,
                SystemClock.Instance,
                new Moq.Mock<IFileService>().Object,
                new Moq.Mock<IUpdateService>().Object,
                startupOptions ?? StartupOptions.Default,
                new Moq.Mock<IPackageIdValidator>().Object);
        }

        [TestMethod]
        public async Task GetPackageChangesAsync_ServerError_ReturnsUnsuccessfulPage()
        {
            var (provider, _) = CreateProvider((_, _) =>
                JsonResponse("boom", HttpStatusCode.InternalServerError));

            var page = await provider.GetPackageChangesAsync(null, null);

            Assert.IsFalse(page.Success);
            Assert.AreEqual(0, page.Packages.Count);
        }

        [TestMethod]
        public void RedownloadMenu_IsOnlyShownWhenShiftWasHeld()
        {
            var (provider, _) = CreateProvider((_, _) => JsonResponse("{}"));

            Assert.IsFalse(CreateViewModel(provider).ShowRedownloadUpdate);
            Assert.IsTrue(CreateViewModel(provider, new StartupOptions { ShowSupportMenu = true }).ShowRedownloadUpdate);
        }

        [TestMethod]
        public async Task HistoryShown_FiresBeforeTheSaveCompletes()
        {
            var saveStarted = new TaskCompletionSource();
            var saveGate = new TaskCompletionSource<bool>();

            var provider = new Moq.Mock<IPackageDataProvider>();
            provider.Setup(p => p.GetByNameAsync(
                    Moq.It.IsAny<string>(), Moq.It.IsAny<bool>(), Moq.It.IsAny<bool>(),
                    Moq.It.IsAny<bool>(), Moq.It.IsAny<string>(), Moq.It.IsAny<CancellationToken>()))
                .ReturnsAsync(new List<Package>());
            provider.Setup(p => p.UpdateRecords(
                    Moq.It.IsAny<List<Package>>(), Moq.It.IsAny<int>(), Moq.It.IsAny<CancellationToken>()))
                .Returns(() =>
                {
                    saveStarted.TrySetResult();
                    return saveGate.Task;
                });

            var windows = new Moq.Mock<IWindowService>();
            windows.Setup(w => w.ShowHistory(Moq.It.IsAny<string>(), Moq.It.IsAny<IReadOnlyList<Package>?>()))
                .Returns(new Package { PackageId = "cv2", Sender_Name = "Sender", Recipient_Phone = "123" });

            var vm = CreateViewModel(provider.Object, windowService: windows.Object);
            vm.SelectedPackage = new Package { Id = 1, PackageId = "cv1", Sender_Name = "Sender" };

            bool historyShown = false;
            vm.HistoryShown += (_, _) => historyShown = true;

            var run = vm.ShowHistoryCommand.ExecuteAsync();

            await saveStarted.Task;
            Assert.IsTrue(historyShown, "Focus restoration must not wait for the network save.");

            saveGate.SetResult(true);
            await run;
        }

        [TestMethod]
        public void RadioStatusChecked_UsesCommandParameter()
        {
            var (provider, _) = CreateProvider((request, _) =>
                request.RequestUri?.AbsolutePath == "/server-date"
                    ? JsonResponse($"{{\"server_time_utc\":\"{DateTimeOffset.UtcNow:o}\"}}")
                    : JsonResponse("{}"));
            var vm = CreateViewModel(provider);

            vm.ExecuteRadioStatusChecked("Scanned");
            Assert.AreEqual(1, vm.ReportLastStatus);
            vm.ExecuteRadioStatusChecked("Shipped");
            Assert.AreEqual(2, vm.ReportLastStatus);
            vm.ExecuteRadioStatusChecked("Arrived");
            Assert.AreEqual(3, vm.ReportLastStatus);
            vm.ExecuteRadioStatusChecked("Delivered");
            Assert.AreEqual(4, vm.ReportLastStatus);
        }
    }
}
