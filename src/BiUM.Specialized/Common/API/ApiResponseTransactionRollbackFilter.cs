using BiUM.Contract.Models.Api;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using System.Threading.Tasks;

namespace BiUM.Specialized.Common.API;

public sealed class ApiResponseTransactionRollbackFilter : IAsyncResultFilter
{
    public const string RollbackRequestedKey = "BiUM.Transaction.RollbackRequested";

    public Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.Result is ObjectResult { Value: ApiResponse response } && !response.Success)
        {
            context.HttpContext.Items[RollbackRequestedKey] = true;
        }

        return next();
    }
}