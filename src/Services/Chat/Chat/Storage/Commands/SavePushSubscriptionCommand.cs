using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Commands;

public record SavePushSubscriptionParameters(
    string UserId, string Endpoint, string P256dh, string Auth, DateTimeOffset CreatedAt);

public delegate void SavePushSubscription(IDocumentSession session, SavePushSubscriptionParameters parameters);

public class SavePushSubscriptionCommand
{
    // An endpoint saved by another user moves to this one: the browser was signed into another account.
    public void Execute(IDocumentSession session, SavePushSubscriptionParameters parameters) =>
        session.Store(new PushSubscriptionDocument
        {
            Id = PushSubscriptionDocument.CreateId(parameters.Endpoint),
            UserId = parameters.UserId,
            Endpoint = parameters.Endpoint,
            P256dh = parameters.P256dh,
            Auth = parameters.Auth,
            CreatedAt = parameters.CreatedAt
        });
}
