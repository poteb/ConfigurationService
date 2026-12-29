using Microsoft.AspNetCore.Mvc.Filters;

namespace pote.Config.Admin.Api.Helpers;

/// <summary>
/// <c>Cache-Control: no-store</c> on every answer of the controller. A resource filter, so that it also covers the automatic
/// 400 of <c>[ApiController]</c>, which stops the request before the action filters.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class NoStoreAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context) =>
        context.HttpContext.Response.Headers.CacheControl = "no-store";

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
