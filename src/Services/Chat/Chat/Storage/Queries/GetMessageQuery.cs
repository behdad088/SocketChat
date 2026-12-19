using Chat.Storage.Documents;
using Marten;

namespace Chat.Storage.Queries;

public record GetMessageParameters(string MessageId);

public abstract record GetMessageResult
{
    public record Success(MessageDocument Message) : GetMessageResult;

    public record NotFound : GetMessageResult;
}

public delegate Task<GetMessageResult> GetMessage(
    IQuerySession session,
    GetMessageParameters parameters,
    CancellationToken ct);

public class GetMessageQuery
{
    public async Task<GetMessageResult> Execute(
        IQuerySession session,
        GetMessageParameters parameters,
        CancellationToken ct)
    {
        var message = await session.LoadAsync<MessageDocument>(parameters.MessageId, ct);

        return message is null
            ? new GetMessageResult.NotFound()
            : new GetMessageResult.Success(message);
    }
}
