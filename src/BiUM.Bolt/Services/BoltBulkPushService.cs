using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Configs;
using BiUM.Specialized.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public interface IBoltBulkPushService
{
    Task<ApiResponse<BoltBulkPushJobDto>> StartAsync(CancellationToken cancellationToken);

    Task<ApiResponse<BoltBulkPushJobDto>> GetAsync(Guid jobId, CancellationToken cancellationToken);
}

public sealed class BoltBulkPushService : SpecializedBase, IBoltBulkPushService
{
    public const string AlreadyRunningMessageCode = "bolt_push_already_running";
    public const string JobNotFoundMessageCode = "bolt_push_job_not_found";

    private readonly BoltBulkPushJobRunner _jobRunner;
    private readonly BoltOptions _boltOptions;

    public BoltBulkPushService(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        _jobRunner = serviceProvider.GetRequiredService<BoltBulkPushJobRunner>();
        _boltOptions = serviceProvider.GetRequiredService<IOptions<BoltOptions>>().Value;
    }

    public async Task<ApiResponse<BoltBulkPushJobDto>> StartAsync(CancellationToken cancellationToken)
    {
        var response = new ApiResponse<BoltBulkPushJobDto>();

        if (!await CanPushAsync(response, cancellationToken))
        {
            return response;
        }

        var job = await _jobRunner.StartAsync(CorrelationContext, cancellationToken);

        if (job is null)
        {
            await AddMessage(response, AlreadyRunningMessageCode, cancellationToken);

            return response;
        }

        response.Value = job;

        return response;
    }

    public async Task<ApiResponse<BoltBulkPushJobDto>> GetAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var response = new ApiResponse<BoltBulkPushJobDto>();

        if (!await CanPushAsync(response, cancellationToken))
        {
            return response;
        }

        var job = await _jobRunner.GetAsync(jobId);

        if (job is null)
        {
            await AddMessage(response, JobNotFoundMessageCode, cancellationToken);

            return response;
        }

        response.Value = job;

        return response;
    }

    private async Task<bool> CanPushAsync(ApiResponse response, CancellationToken cancellationToken)
    {
        var deniedMessageCode = _boltOptions.GetWriteDeniedMessageCode(CorrelationContext.TenantId, CorrelationContext.ApplicationId);

        if (deniedMessageCode is null)
        {
            return true;
        }

        await AddMessage(response, deniedMessageCode, cancellationToken);

        return false;
    }
}