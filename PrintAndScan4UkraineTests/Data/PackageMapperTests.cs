using PrintAndScan4Ukraine.Data;
using PrintAndScan4Ukraine.Data.Dto;
using PrintAndScan4Ukraine.Model;

namespace PrintAndScan4UkraineTests.Data
{
    [TestClass]
    public class PackageMapperTests
    {
        [TestMethod]
        public void ParseContents_Empty_ReturnsEmptyCollection()
        {
            Assert.AreEqual(0, PackageMapper.ParseContents(null).Count);
            Assert.AreEqual(0, PackageMapper.ParseContents("").Count);
            Assert.AreEqual(0, PackageMapper.ParseContents("   ").Count);
        }

        [TestMethod]
        public void ParseContents_MapsNameAndAmount()
        {
            var result = PackageMapper.ParseContents("""[{"Name":"Shoes","Amount":3}]""");

            Assert.AreEqual(1, result.Count);
            Assert.AreEqual("Shoes", result[0].Name);
            Assert.AreEqual(3, result[0].Amount);
        }

        [TestMethod]
        public void ParseContents_InvalidJson_ReturnsEmptyCollection()
        {
            Assert.AreEqual(0, PackageMapper.ParseContents("not json").Count);
        }

        [TestMethod]
        public void ToModel_PackageDto_MapsFieldsAndContents()
        {
            var dto = new PackageDto
            {
                Id = 7,
                PackageId = "cv123456789us",
                Sender_Name = "Alice",
                Recipient_Phone = "123",
                Weight = 1.5,
                Value = 20,
                Delivery = true,
                Contents = """[{"Name":"Shoes","Amount":2}]"""
            };

            var package = PackageMapper.ToModel(dto);

            Assert.AreEqual(7, package.Id);
            Assert.AreEqual("cv123456789us", package.PackageId);
            Assert.AreEqual("Alice", package.Sender_Name);
            Assert.AreEqual(1.5, package.Weight);
            Assert.AreEqual(20, package.Value);
            Assert.IsTrue(package.Delivery);
            Assert.AreEqual(1, package.Recipient_Contents.Count);
            Assert.AreEqual("Shoes", package.Recipient_Contents[0].Name);
        }

        [TestMethod]
        public void ToModel_UserDto_MapsAccessFlags()
        {
            var user = PackageMapper.ToModel(new UserDto
            {
                Id = 3,
                ComputerName = "PC",
                Access = (short)(Access.SeePackages | Access.Ship),
                Lang = "ru"
            });

            Assert.AreEqual(3, user.Id);
            Assert.AreEqual("PC", user.ComputerName);
            Assert.IsTrue(user.Access.HasFlag(Access.SeePackages));
            Assert.IsTrue(user.Access.HasFlag(Access.Ship));
            Assert.AreEqual("ru", user.Lang);
        }

        [TestMethod]
        public void ToModel_SyncPage_MapsMetadata()
        {
            var page = PackageMapper.ToModel(new PackageSyncPageDto
            {
                Packages = [new PackageDto { Id = 1, PackageId = "cv1" }],
                NextCursor = "abc",
                ServerTime = "2026-01-01 10:00:00"
            });

            Assert.AreEqual(1, page.Packages.Count);
            Assert.AreEqual("abc", page.NextCursor);
            Assert.AreEqual("2026-01-01 10:00:00", page.ServerTime);
        }
    }
}
