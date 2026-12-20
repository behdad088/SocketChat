using Chat.Api.Authentication;
using Chat.Storage.Queries;
using Marten;

namespace Chat.Api.Features.GetMessage;

public class Endpoint(
    IDocumentStore store,
    Chat.Storage.Queries.GetMessage getMessage,
    GetConversation getConversation) : Endpoint<Request, MessageResponse>
{
    public override void Configure()
    {
        Get("/chat/messages/{MessageId}");
        DontCatchExceptions();
        Version(1);
    }

    public override async Task HandleAsync(Request req, CancellationToken ct)
    {
        await using var session = store.QuerySession();
        if (await getMessage(session, new GetMessageParameters(req.MessageId), ct) is not GetMessageResult.Success found ||
            await getConversation(session, new GetConversationParameters(found.Message.ConversationId), ct)
                is not GetConversationResult.Success conversation ||
            !conversation.Conversation.Participants.Contains(User.UserId()))
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.OkAsync(MessageResponse.From(found.Message), ct);
    }
}
