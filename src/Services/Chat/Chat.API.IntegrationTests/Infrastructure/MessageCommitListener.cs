using Chat.Storage.Documents;
using Marten;
using Marten.Services;

namespace Chat.API.IntegrationTests.Infrastructure;

public sealed class MessageCommitListener(ChatFaults faults) : DocumentSessionListenerBase
{
    public override async Task AfterCommitAsync(IDocumentSession session, IChangeSet commit, CancellationToken token)
    {
        foreach (var message in commit.Inserted.Concat(commit.Updated).OfType<MessageDocument>())
            await faults.RunAfterMessageCommitAsync(message.Id, token);
    }
}
