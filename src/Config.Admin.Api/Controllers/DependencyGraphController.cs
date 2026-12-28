using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using pote.Config.Admin.Api.Model.RequestResponse;
using pote.Config.Admin.Api.Services;
using Microsoft.AspNetCore.Authorization;
using pote.Config.Admin.Api.Auth;

namespace pote.Config.Admin.Api.Controllers;

[ApiController]
[Route("[controller]")]
[Authorize(Policy = AuthPolicies.RealUser)]
public class DependencyGraphController : ControllerBase
{
    private readonly ILogger<DependencyGraphController> _logger;
    private readonly IDependencyGraphService _dependencyGraphService;
    private readonly IMemoryCache _memoryCache;

    public DependencyGraphController(ILogger<DependencyGraphController> logger, IDependencyGraphService dependencyGraphService, IMemoryCache memoryCache)
    {
        _logger = logger;
        _dependencyGraphService = dependencyGraphService;
        _memoryCache = memoryCache;
    }
    
    [HttpGet]
    public async Task<ActionResult<DependencyGraphResponse>> Get(CancellationToken cancellationToken)
    {
        try
        {
            var slot = _memoryCache.Get<CachedGraph>(DependencyGraphService.CacheName);
            if (slot?.Response is { } cached)
                return Ok(cached);

            // The slot is in the cache before the build reads data, and the build never writes to the cache after that. So a
            // save that clears the cache during the build removes the slot, and the old graph cannot come back (DARK-63).
            if (slot == null)
            {
                slot = new CachedGraph();
                _memoryCache.Set(DependencyGraphService.CacheName, slot, TimeSpan.FromDays(1));
            }

            var response = await _dependencyGraphService.GetDependencyGraphAsync(cancellationToken);
            // The data provider skips a header that it cannot read, also after a cancel: that graph can be incomplete.
            if (!cancellationToken.IsCancellationRequested)
                slot.Response = response;
            return Ok(response);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting dependency graph");
            return Problem(ex.Message);
        }
    }

    /// <summary>The place of a graph in the cache. It is empty until a build ends; builds that overlap share it.</summary>
    private sealed class CachedGraph
    {
        public volatile DependencyGraphResponse? Response;
    }
}