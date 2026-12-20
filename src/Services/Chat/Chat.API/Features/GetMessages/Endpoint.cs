using Chat.Api.Authentication;
using Chat.Storage.Queries;
using Marten;

namespace Chat.Api.Features.GetMessages;

public class Endpoint(
    IDocumentStore store,
    GetConversation getConversation,
    GetMessagesPage getMessagesPage) : Endpoint<Request, Response>
{
    public override void Configure()
    {
        Get("/chat/conversations/{ConversationId}/messages");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        await using var session = store.QuerySession();
        var conversation = await getConversation(session, new GetConversationParameters(req.ConversationId), ct);
        if (conversation is not GetConversationResult.Success success ||
            !success.Conversation.Participants.Contains(User.UserId()))
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var page = await getMessagesPage(
            session, new GetMessagesPageParameters(req.ConversationId, req.Before, req.Limit), ct);
        await Send.OkAsync(new Response(page.Messages.Select(MessageResponse.From).ToList(), page.Next), ct);
    }
}
