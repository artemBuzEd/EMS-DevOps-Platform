using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace UserProfileService.IntegrationTests.Infrastructure;

public sealed class FailingProfileWrites : DbCommandInterceptor
{
    private int _armed;

    public void FailNext() => Interlocked.Exchange(ref _armed, 1);

    public override InterceptionResult<int> NonQueryExecuting(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        ThrowIfArmed(command);
        return base.NonQueryExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ThrowIfArmed(command);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    private void ThrowIfArmed(DbCommand command)
    {
        if (command.CommandText.Contains("UPDATE \"UserProfile\"")
            && Interlocked.CompareExchange(ref _armed, 0, 1) == 1)
        {
            throw new InvalidOperationException("simulated database failure");
        }
    }
}
