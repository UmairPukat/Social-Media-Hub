using Microsoft.AspNetCore.Mvc;
using SocialMedia.Api.Extensions;
using SocialMedia.Application.DTOs.Inbox;
using SocialMedia.Application.Interfaces;

namespace SocialMedia.Api.Controllers.Common;

public abstract class ProcessInboxControllerBase : ControllerBase
{
    private readonly IInboxService _inboxService;

    protected ProcessInboxControllerBase(IInboxService inboxService)
    {
        _inboxService = inboxService;
    }

    protected abstract string MenuType { get; }

    [HttpGet("inbox")]
    public async Task<IActionResult> GetInbox(string? platformCode = null, string? itemKind = null)
    {
        var filter = new InboxFilterRequest
        {
            PlatformCode = platformCode,
            ItemKind = itemKind,
            MenuType = MenuType
        };
        var response = await _inboxService.GetInboxAsync(User.GetUserId(), filter);
        return Ok(response);
    }

    [HttpGet("inbox/media")]
    public async Task<IActionResult> GetInboxMedia(string postId)
    {
        var file = await _inboxService.GetPostMediaAsync(User.GetUserId(), postId, MenuType);
        if (file is null)
            return NotFound();

        return File(file.Bytes, file.ContentType);
    }

    [HttpPost("inbox/comments/{id:guid}/reply")]
    public async Task<IActionResult> ReplyToComment(Guid id, [FromBody] ReplyCommentRequest model)
    {
        model.MenuType = MenuType;
        var response = await _inboxService.ReplyToCommentAsync(User.GetUserId(), id, model);
        return Ok(response);
    }

    [HttpPost("inbox/messages/{id:guid}/reply")]
    public async Task<IActionResult> ReplyToMessage(Guid id, [FromBody] ReplyMessageRequest model)
    {
        model.MenuType = MenuType;
        var response = await _inboxService.ReplyToMessageAsync(User.GetUserId(), id, model);
        return Ok(response);
    }

    [HttpPost("inbox/comments/{id:guid}/hide")]
    public async Task<IActionResult> HideComment(Guid id, [FromBody] HideCommentRequest model)
    {
        model.MenuType = MenuType;
        var response = await _inboxService.HideCommentAsync(User.GetUserId(), id, model);
        return Ok(response);
    }

    [HttpDelete("inbox/comments/{id:guid}")]
    public async Task<IActionResult> DeleteComment(Guid id)
    {
        var response = await _inboxService.DeleteCommentAsync(User.GetUserId(), id, MenuType);
        return Ok(response);
    }

    [HttpDelete("inbox/messages/{id:guid}")]
    public async Task<IActionResult> DeleteMessage(Guid id)
    {
        var response = await _inboxService.DeleteMessageAsync(User.GetUserId(), id, MenuType);
        return Ok(response);
    }

    [HttpPost("inbox/conversations/{id:guid}/read")]
    public async Task<IActionResult> MarkRead(Guid id)
    {
        var response = await _inboxService.MarkReadAsync(User.GetUserId(), id, MenuType);
        return Ok(response);
    }

    /// <summary>
    /// Reads Business Asset User Profile Access fields for a Facebook comment or Messenger sender.
    /// </summary>
    [HttpGet("inbox/facebook-user-profile")]
    public async Task<IActionResult> GetFacebookUserProfile(
        [FromQuery] string? facebookUserId = null,
        [FromQuery] Guid? itemId = null,
        [FromQuery] string? itemKind = null,
        CancellationToken cancellationToken = default)
    {
        var response = await _inboxService.GetFacebookUserProfileAsync(
            User.GetUserId(),
            new FacebookUserProfileRequest
            {
                FacebookUserId = facebookUserId,
                ItemId = itemId,
                ItemKind = itemKind,
                MenuType = MenuType
            },
            cancellationToken);
        return Ok(response);
    }
}
