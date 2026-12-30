using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Commands;

// A null UserId deletes the subscription whoever owns it.
public record DeletePushSubscriptionParameters(string Endpoint, string? UserId);

public delegate void DeletePushSubscription(IDocumentSession session, DeletePushSubscriptionParameters parameters);

public class DeletePushSubscriptionCommand
{
    public void Execute(IDocumentSession session, DeletePushSubscriptionParameters parameters)
    {
        var id = PushSubscriptionDocument.CreateId(parameters.Endpoint);
        if (parameters.UserId is { } userId)
            session.DeleteWhere<PushSubscriptionDocument>(
                subscription => subscription.Id == id && subscription.UserId == userId);
        else
            session.Delete<PushSubscriptionDocument>(id);
    }
}
