using BiUM.Contract.Models.Api;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public interface IBoltPushSource
{
    public const int DefaultBatchSize = 500;

    string Name { get; }

    int Order { get; }

    int BatchSize => 1;

    Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken);

    Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken);

    async Task<ApiResponse> PushBatchAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        foreach (var id in ids)
        {
            response.AddMessage(await PushAsync(id, cancellationToken));
        }

        return response;
    }
}