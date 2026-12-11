using SocialMedia.Application.DTOs.Common;
using SocialMedia.Application.DTOs.Inbox;

namespace SocialMedia.Application.Interfaces;

public interface IInboxService
{
    Task<ApiResponse<IReadOnlyList<InboxItemDto>>> GetInboxAsync(Guid userId, InboxFilterRequest? filter = null, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> ReplyToCommentAsync(Guid userId, Guid commentId, ReplyCommentRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> HideCommentAsync(Guid userId, Guid commentId, HideCommentRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> DeleteCommentAsync(Guid userId, Guid commentId, string? menuType = null, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> ReplyToMessageAsync(Guid userId, Guid messageId, ReplyMessageRequest request, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> DeleteMessageAsync(Guid userId, Guid messageId, string? menuType = null, CancellationToken cancellationToken = default);
    Task<ApiResponse<object>> MarkReadAsync(Guid userId, Guid conversationId, string? menuType = null, CancellationToken cancellationToken = default);
    Task<InboxMediaFile?> GetPostMediaAsync(Guid userId, string postExternalId, string menuType, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads Facebook Business Asset User Profile Access fields for a comment or Messenger sender.
    /// </summary>
    Task<ApiResponse<FacebookInboxUserProfileDto>> GetFacebookUserProfileAsync(
        Guid userId,
        FacebookUserProfileRequest request,
        CancellationToken cancellationToken = default);
}

public sealed record InboxMediaFile(byte[] Bytes, string ContentType);
