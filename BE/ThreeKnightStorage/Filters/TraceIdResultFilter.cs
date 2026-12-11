using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using ThreeKnightStorage.Contracts.Common;
using System.Diagnostics;

namespace ThreeKnightStorage.Filters;

public sealed class TraceIdResultFilter : IResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult { Value: IApiResponse response } && string.IsNullOrWhiteSpace(response.TraceId))
        {
            response.TraceId = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
        }
    }

    public void OnResultExecuted(ResultExecutedContext context) { }
}
