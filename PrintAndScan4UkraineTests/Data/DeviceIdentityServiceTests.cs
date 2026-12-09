using PrintAndScan4Ukraine.Data;
using System.Net;
using System.Net.Http;
using System.Text;

namespace PrintAndScan4Ukraine.Data.Tests
{
    [TestClass]
    public class DeviceIdentityServiceTests
    {
        [TestMethod]
        public void DeviceSecret_IsStableAcrossCalls()
        {
            var dir = Path.Combine(Path.GetTempPath(), "pas4u-device-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                var service = new DeviceIdentityService(dir);

                var first = service.GetOrCreateDeviceSecret();
                var second = service.GetOrCreateDeviceSecret();

                Assert.AreEqual(first, second);
                Assert.IsTrue(File.Exists(Path.Combine(dir, "device.key")));
                Assert.IsFalse(File.ReadAllText(Path.Combine(dir, "device.key")).Contains(first));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [TestMethod]
        public void Session_RoundTripsAndClears()
        {
            var dir = Path.Combine(Path.GetTempPath(), "pas4u-session-tests-" + Guid.NewGuid().ToString("N"));
            try
            {
                var service = new DeviceIdentityService(dir);
                var expires = DateTimeOffset.UtcNow.AddHours(1);

                service.SaveSession("token-123", expires);
                var loaded = service.LoadSession();

                Assert.AreEqual("token-123", loaded.Token);
                Assert.IsNotNull(loaded.Expires);
                Assert.IsTrue(Math.Abs((loaded.Expires!.Value - expires).TotalSeconds) < 1);

                service.ClearSession();
                Assert.IsNull(service.LoadSession().Token);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }
    }
}
