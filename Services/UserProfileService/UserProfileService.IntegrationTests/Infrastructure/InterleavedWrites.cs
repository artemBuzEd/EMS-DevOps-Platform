using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace UserProfileService.IntegrationTests.Infrastructure;

// runs a competing write after a request has loaded its row and before it opens its transaction
public sealed class InterleavedWrites : DbTransactionInterceptor
{
    private Func<Task>? _write;

    public void BeforeNextTransaction(Func<Task> write) => _write = write;

    public override async ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
        DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _write, null) is { } write)
            await write();
        return result;
    }
}
