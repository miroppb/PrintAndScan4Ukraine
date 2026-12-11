using PrintAndScan4Ukraine.Model;
using System.Collections.ObjectModel;

namespace PrintAndScan4UkraineTests.Model
{
    [TestClass]
    public class PackageTests
    {
        [TestMethod]
        public void EditingWithoutTracking_DoesNotMarkModified()
        {
            var package = new Package();

            package.Sender_Name = "Name";

            Assert.IsFalse(package.Modified);
        }

        [TestMethod]
        public void EditingWithTracking_MarksModified()
        {
            var package = new Package { TrackChanges = true };

            package.Sender_Name = "Name";

            Assert.IsTrue(package.Modified);
        }

        [TestMethod]
        public void AddingContents_WithTracking_MarksModified()
        {
            var package = new Package { TrackChanges = true };

            package.Recipient_Contents.Add(new Contents { Name = "Shoes", Amount = 1 });

            Assert.IsTrue(package.Modified);
        }

        [TestMethod]
        public void EditingContentsItem_WithTracking_MarksModified()
        {
            var contents = new Contents { Name = "Shoes", Amount = 1 };
            var package = new Package
            {
                TrackChanges = true,
                Recipient_Contents = new ObservableCollection<Contents> { contents }
            };
            Assert.IsFalse(package.Modified);

            contents.Amount = 2;

            Assert.IsTrue(package.Modified);
        }

        [TestMethod]
        public void Contents_IsAProjectionOfRecipientContents()
        {
            var package = new Package();

            Assert.AreEqual("[]", package.Contents);

            package.Recipient_Contents.Add(new Contents { Name = "Shoes", Amount = 2 });

            StringAssert.Contains(package.Contents, "Shoes");
            StringAssert.Contains(package.Contents, "2");
        }
    }
}
