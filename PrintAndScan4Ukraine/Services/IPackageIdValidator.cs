using PrintAndScan4Ukraine.Data;
using System.Threading;
using System.Threading.Tasks;

namespace PrintAndScan4Ukraine.Services
{
    /// <summary>
    /// Checks a package ID against the server. Extracted from <c>Package</c>
    /// so the model has no network dependency and the check can be faked in
    /// tests.
    /// </summary>
    public interface IPackageIdValidator
    {
        Task<bool> ExistsAsync(string packageId, CancellationToken cancellationToken = default);
    }

    public sealed class PackageIdValidator(IPackageDataProvider packageDataProvider) : IPackageIdValidator
    {
        public Task<bool> ExistsAsync(string packageId, CancellationToken cancellationToken = default)
            => packageDataProvider.VerifyIfExists(packageId, cancellationToken);
    }
}
