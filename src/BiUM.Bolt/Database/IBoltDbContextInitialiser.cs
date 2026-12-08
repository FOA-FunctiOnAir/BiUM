using BiUM.Bolt.Services;
using BiUM.Specialized.Database;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Database;

public interface IBoltDbContextInitialiser : IDbContextInitialiser
{
    Task<BoltEqualizeResult> EqualizeAsync(CancellationToken cancellationToken = default);

    Task<BoltPendingInfo> GetPendingAsync(CancellationToken cancellationToken = default);
}