using BiUM.Contract.Models.Api;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public interface IBoltPushSource
{
    string Name { get; }

    int Order { get; }

    Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken);

    Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken);
}