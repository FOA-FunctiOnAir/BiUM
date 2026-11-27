using BiUM.Core.Database.Native;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Database.Native;

internal sealed class NativeDatabaseHealthCheck : IHealthCheck
{
    private readonly INativeDatabase _database;

    public NativeDatabaseHealthCheck(INativeDatabase database)
    {
        _database = database;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await _database.ExecuteAsync(new PingCommand(), cancellationToken);

            return HealthCheckResult.Healthy();
        }
        catch (Exception ex)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, exception: ex);
        }
    }

    private sealed record PingCommand : NativeSqlCommand
    {
        public override string Sql => "SELECT 1";
    }
}