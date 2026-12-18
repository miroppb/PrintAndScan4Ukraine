using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.Services;
using PrintAndScan4Ukraine.ViewModel;
using PrintAndScan4UkraineTests.Fakes;
using System.Collections.ObjectModel;
using System.Linq;

namespace PrintAndScan4UkraineTests.ViewModel
{
    [TestClass]
    public class SearchViewModelTests
    {
        [TestMethod]
        [DataRow("123456789", "cv123456789us")]
        [DataRow(" 123 456 789 ", "cv123456789us")]
        [DataRow("cv123456789us", "cv123456789us")]
        [DataRow("CV123456789US", "cv123456789us")]
        [DataRow("cv123456789", "cv123456789us")]
        [DataRow("cv3003107us", "cv3003107us")]
        [DataRow("", "")]
        public void NormalizePackageIdTest(string input, string expected)
        {
            Assert.AreEqual(expected, SearchViewModel.NormalizePackageId(input));
        }

        [TestMethod]
        public void NormalizePackageId_Null_ReturnsEmpty()
        {
            Assert.AreEqual(string.Empty, SearchViewModel.NormalizePackageId(null));
        }

        [TestMethod]
        public void MapPackagesAndStatusesToLess_MapsDelivery()
        {
            var provider = new APIPackageDataProvider(new FakeApiService());
            var packages = new List<Package>
            {
                new() { PackageId = "cv123456789us", Delivery = true },
                new() { PackageId = "cv123456788us", Delivery = false }
            };

            var result = provider.MapPackagesAndStatusesToLess(packages, []);

            Assert.AreEqual("✔", result[0].Delivery);
            Assert.AreEqual(string.Empty, result[1].Delivery);
        }

        [TestMethod]
        public void FilteredShipments_FiltersByEveryField()
        {
            var vm = new SearchViewModel(
                new Moq.Mock<IPackageDataProvider>().Object,
                NullDialogService.Instance,
                new Moq.Mock<IWindowService>().Object)
            {
                PreviousShipments = new ObservableCollection<Package_less>
                {
                    new() { PackageId = "cv1", Recipient_Name = "Alice", Recipient_Address = "Kyiv" },
                    new() { PackageId = "cv2", Recipient_Name = "Bob", Recipient_Address = "Lviv" }
                }
            };

            vm.SearchText = "alice";
            Assert.AreEqual(1, vm.FilteredShipments.Cast<object>().Count());

            vm.SearchText = "lviv";
            Assert.AreEqual(1, vm.FilteredShipments.Cast<object>().Count());

            vm.SearchText = "cv";
            Assert.AreEqual(2, vm.FilteredShipments.Cast<object>().Count());

            vm.SearchText = "";
            Assert.AreEqual(2, vm.FilteredShipments.Cast<object>().Count());
        }

        [TestMethod]
        public void HistoryFilter_MatchesSenderAndCountsVisibleRows()
        {
            var vm = new HistoryViewModel
            {
                PreviousShipments = new ObservableCollection<Package>
                {
                    new() { PackageId = "cv1", Sender_Name = "Alice" },
                    new() { PackageId = "cv2", Sender_Name = "Bob" }
                }
            };

            vm.SearchText = "bob";

            Assert.AreEqual(1, vm.VisibleCount);
            StringAssert.Contains(vm.ResultsSummary, "1 of 2");
        }
    }
}
