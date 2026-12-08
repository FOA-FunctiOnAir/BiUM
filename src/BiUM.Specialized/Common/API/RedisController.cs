using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Attributes;
using BiUM.Core.Observability;
using BiUM.Specialized.Services.RedisAdmin;
using Microsoft.AspNetCore.Mvc;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Common.API;

[ApiController]
[BiUMBaseRoute]
[ServiceCatalog(false)]
[ServiceCallMetric(false)]
public class RedisController : ApiControllerBase
{
    private readonly IRedisAdminService _redisAdminService;

    public RedisController(IRedisAdminService redisAdminService)
    {
        _redisAdminService = redisAdminService;
    }

    [HttpGet]
    public Task<PaginatedApiResponse<RedisKeyDto>> GetKeys([FromQuery] RedisKeysQuery query, CancellationToken cancellationToken)
    {
        return _redisAdminService.GetKeysAsync(query, cancellationToken);
    }

    [HttpGet]
    public Task<ApiResponse<RedisKeyDetailDto>> GetKey([FromQuery] string? key, CancellationToken cancellationToken)
    {
        return _redisAdminService.GetKeyAsync(key, cancellationToken);
    }

    [HttpPost]
    public Task<ApiResponse> SetKeyTtl([FromBody] RedisKeyTtlCommand command, CancellationToken cancellationToken)
    {
        return _redisAdminService.SetKeyTtlAsync(command, cancellationToken);
    }

    [HttpPost]
    public Task<ApiResponse> SetKeyValue([FromBody] RedisKeyValueCommand command, CancellationToken cancellationToken)
    {
        return _redisAdminService.SetKeyValueAsync(command, cancellationToken);
    }

    [HttpPost]
    public Task<ApiResponse> DeleteKey([FromBody] RedisKeyCommand command, CancellationToken cancellationToken)
    {
        return _redisAdminService.DeleteKeyAsync(command, cancellationToken);
    }

    [HttpGet]
    public Task<ApiResponse<RedisDeletePreviewDto>> GetDeletePreview([FromQuery] string? pattern, CancellationToken cancellationToken)
    {
        return _redisAdminService.GetDeletePreviewAsync(pattern, cancellationToken);
    }

    [HttpPost]
    public Task<ApiResponse<RedisDeleteResultDto>> DeleteKeysByPattern([FromBody] RedisPatternCommand command, CancellationToken cancellationToken)
    {
        return _redisAdminService.DeleteKeysByPatternAsync(command, cancellationToken);
    }
}