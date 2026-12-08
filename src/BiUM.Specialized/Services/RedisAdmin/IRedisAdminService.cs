using BiUM.Contract.Models.Api;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.RedisAdmin;

public interface IRedisAdminService
{
    Task<PaginatedApiResponse<RedisKeyDto>> GetKeysAsync(RedisKeysQuery query, CancellationToken cancellationToken);
    Task<ApiResponse<RedisKeyDetailDto>> GetKeyAsync(string? key, CancellationToken cancellationToken);
    Task<ApiResponse> SetKeyTtlAsync(RedisKeyTtlCommand command, CancellationToken cancellationToken);
    Task<ApiResponse> SetKeyValueAsync(RedisKeyValueCommand command, CancellationToken cancellationToken);
    Task<ApiResponse> DeleteKeyAsync(RedisKeyCommand command, CancellationToken cancellationToken);
    Task<ApiResponse<RedisDeletePreviewDto>> GetDeletePreviewAsync(string? pattern, CancellationToken cancellationToken);
    Task<ApiResponse<RedisDeleteResultDto>> DeleteKeysByPatternAsync(RedisPatternCommand command, CancellationToken cancellationToken);
}