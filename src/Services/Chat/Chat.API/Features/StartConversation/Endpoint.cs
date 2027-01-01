using Chat.Api.Authentication;
using Chat.Api.RateLimiting;
using Chat.Api.Redis;
using Chat.Storage.Documents;
using Chat.Storage.Commands;
using Chat.Storage.Queries;
using Marten;

namespace Chat.Api.Features.StartConversation;

public class Endpoint(
    IDocumentStore store,
    GetProfile getProfile,
    Chat.Storage.Commands.StartConversation startConversation,
    TimeProvider timeProvider,
    IRateLimiter rateLimiter,
    IConversationMembershipCache membershipCache) : Endpoint<Request, Response>
{
    public override void Configure()
    {
        Post("/chat/conversations");
        Policies(ChatPolicies.CanRead, ChatPolicies.CanWrite);
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        var caller = User.UserId();
        if (req.RecipientId == caller)
            ThrowError(r => r.RecipientId, "A conversation needs another user.");

        await using (var session = store.QuerySession())
        {
            if (await getProfile(session, new GetProfileParameters(req.RecipientId), ct) is GetProfileResult.NotFound)
            {
                await Send.NotFoundAsync(ct);
                return;
            }

            var channelId = UserChannelDocument.CreateId(caller, req.RecipientId);
            if (await session.LoadAsync<UserChannelDocument>(channelId, ct) is null)
            {
                var decision = await rateLimiter.TakeAsync(caller, RateLimitedAction.NewChat);
                if (!decision.IsAllowed)
                {
                    await HttpContext.SendTooManyRequestsAsync(decision.RetryAfter, ct);
                    return;
                }
            }
        }

        var attempt = await WriteConflictRetry.RunAsync(
            store,
            session => startConversation(
                session, new StartConversationParameters(caller, req.RecipientId, timeProvider.GetUtcNow()), ct),
            ct);

        if (attempt is WriteAttempt<StartConversationResult>.Saved { Value: var result })
            await TryCacheParticipantsAsync(result.ConversationId, [caller, req.RecipientId]);

        switch (attempt)
        {
            case WriteAttempt<StartConversationResult>.Saved { Value: StartConversationResult.Started started }:
                await Send.ResponseAsync(new Response(started.ConversationId), StatusCodes.Status201Created, ct);
                break;
            case WriteAttempt<StartConversationResult>.Saved { Value: var existing }:
                await Send.OkAsync(new Response(existing.ConversationId), ct);
                break;
            default:
                await Send.ResultAsync(TypedResults.Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "Conflict",
                    detail: "The conversation could not be saved. Try again."));
                break;
        }
    }

    private async Task TryCacheParticipantsAsync(string conversationId, IReadOnlyList<string> participants)
    {
        try
        {
            await membershipCache.SetAsync(conversationId, participants);
        }
        catch (MembershipCacheUnavailableException exception)
        {
            Logger.LogWarning(exception, "Could not cache the participants of {ConversationId}", conversationId);
        }
    }
}
