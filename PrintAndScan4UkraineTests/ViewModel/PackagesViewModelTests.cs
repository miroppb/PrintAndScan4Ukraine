using Moq;
using Newtonsoft.Json;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.Services;
using PrintAndScan4Ukraine.ViewModel;
using PrintAndScan4UkraineTests.Fakes;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PrintAndScan4UkraineTests.ViewModel
{
    [TestClass]
    public class PackagesViewModelTests
    {
        private static PackagesViewModel Create(
            FakePackageDataProvider provider,
            IFileService? fileService = null)
        {
            var userContext = new UserContext();
            userContext.Set(new Users());

            return new PackagesViewModel(
                provider,
                userContext,
                new FakeDialogService(),
                new Mock<IWindowService>().Object,
                SystemClock.Instance,
                fileService ?? new Mock<IFileService>().Object,
                new Mock<IUpdateService>().Object,
                StartupOptions.Default,
                new Mock<IPackageIdValidator>().Object);
        }

        [TestMethod]
        public async Task Save_SerializesConcurrentSaves()
        {
            int active = 0;
            int maxActive = 0;

            var provider = new FakePackageDataProvider
            {
                UpdateRecordsHandler = async (_, _, _) =>
                {
                    int now = Interlocked.Increment(ref active);
                    maxActive = System.Math.Max(maxActive, now);
                    await Task.Delay(50);
                    Interlocked.Decrement(ref active);
                    return true;
                }
            };

            var vm = Create(provider);
            var package = new Package { Id = 1, PackageId = "cv1" };

            var results = await Task.WhenAll(vm.Save(package), vm.Save(package));

            Assert.IsTrue(results.All(r => r));
            Assert.AreEqual(1, maxActive, "The save gate must allow only one API call at a time.");
        }

        [TestMethod]
        public async Task Export_WhenTheUserCancelsTheFileDialog_DoesNothing()
        {
            var provider = new FakePackageDataProvider();
            var files = new Mock<IFileService>();
            files.Setup(f => f.PickSaveFile(It.IsAny<string>(), It.IsAny<string>()))
                .Returns((string?)null);

            var vm = Create(provider, files.Object);

            bool result = await vm.Export([new Package { PackageId = "cv1" }]);

            Assert.IsFalse(result);
            Assert.AreEqual(0, provider.GetAllStatusesCalls);
        }

        [TestMethod]
        public async Task SelectedPackageRace_KeepsTheNewestStatus()
        {
            var firstStatus = new TaskCompletionSource<IEnumerable<Package_Status>?>();

            var provider = new FakePackageDataProvider
            {
                GetStatusByPackageHandler = (id, _) => id == "cv1"
                    ? firstStatus.Task
                    : Task.FromResult<IEnumerable<Package_Status>?>(
                        [new Package_Status { PackageId = "cv2", Status = 2 }])
            };

            var vm = Create(provider);
            var first = new Package { Id = 1, PackageId = "cv1" };
            var second = new Package { Id = 2, PackageId = "cv2" };
            vm.Packages.Add(first);
            vm.Packages.Add(second);

            vm.SelectedPackage = first;
            vm.SelectedPackage = second;

            await WaitUntilAsync(() => vm.SelectedPackageLastStatus?.PackageId == "cv2");

            // The slow response for the previous selection must be discarded.
            firstStatus.SetResult([new Package_Status { PackageId = "cv1", Status = 1 }]);
            await Task.Delay(50);

            Assert.AreEqual("cv2", vm.SelectedPackageLastStatus?.PackageId);
        }

        [TestMethod]
        public async Task LoadAsync_Offline_UsesTheCache()
        {
            string path = Path.Combine(Path.GetTempPath(), $"pas4u-cache-{System.Guid.NewGuid():N}.json");
            try
            {
                var cache = new PackageCache
                {
                    Version = 2,
                    SyncToken = "token",
                    Packages = [new Package { Id = 1, PackageId = "cv1" }]
                };
                File.WriteAllText(path, JsonConvert.SerializeObject(cache));

                var vm = Create(new FakePackageDataProvider());
                vm.CachePath = path;
                vm.IsOnline = false;

                bool loaded = await vm.LoadAsync();

                Assert.IsTrue(loaded);
                Assert.AreEqual(1, vm.Packages.Count);
                Assert.AreEqual("cv1", vm.Packages[0].PackageId);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        private static async Task WaitUntilAsync(System.Func<bool> condition, int timeoutMs = 2000)
        {
            var started = System.Environment.TickCount;
            while (!condition())
            {
                if (System.Environment.TickCount - started > timeoutMs)
                    throw new System.TimeoutException("Condition was not met in time.");
                await Task.Delay(10);
            }
        }
    }
}
