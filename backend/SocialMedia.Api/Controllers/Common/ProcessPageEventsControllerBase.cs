using Microsoft.AspNetCore.Mvc;
using SocialMedia.Api.Extensions;
using SocialMedia.Application.Interfaces;

namespace SocialMedia.Api.Controllers.Common;

public abstract class ProcessPageEventsControllerBase : ControllerBase
{
    private readonly IPageEventsService _pageEvents;

    protected ProcessPageEventsControllerBase(IPageEventsService pageEvents)
    {
        _pageEvents = pageEvents;
    }

    protected abstract string MenuType { get; }

    /// <summary>Reads events for the connected Facebook Page. Permission: pages_events.</summary>
    [HttpGet("page-events")]
    public async Task<IActionResult> GetPageEvents(
        [FromQuery] string? timeFilter = "upcoming",
        CancellationToken cancellationToken = default)
    {
        var response = await _pageEvents.GetAsync(User.GetUserId(), MenuType, timeFilter, cancellationToken);
        return Ok(response);
    }
}
