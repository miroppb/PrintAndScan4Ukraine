using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Model;
using PrintAndScan4Ukraine.ViewModel;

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
            var provider = new APIPackageDataProvider(new ApiService());
            var packages = new List<Package>
            {
                new() { PackageId = "cv123456789us", Delivery = true },
                new() { PackageId = "cv123456788us", Delivery = false }
            };

            var result = provider.MapPackagesAndStatusesToLess(packages, []);

            Assert.AreEqual("✔", result[0].Delivery);
            Assert.AreEqual(string.Empty, result[1].Delivery);
        }
    }
}
