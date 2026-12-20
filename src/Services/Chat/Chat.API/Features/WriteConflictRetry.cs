using Chat.Storage;
using Marten;

namespace Chat.Api.Features;

public abstract record WriteAttempt<T>
{
    public sealed record Saved(T Value) : WriteAttempt<T>;

    public sealed record Conflicted : WriteAttempt<T>;
}

public static class WriteConflictRetry
{
    public const int MaxAttempts = 3;

    public static async Task<WriteAttempt<T>> RunAsync<T>(
        IDocumentStore store,
        Func<IDocumentSession, Task<T>> write,
        CancellationToken ct)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            await using var session = store.LightweightSession();
            try
            {
                var value = await write(session);
                await session.SaveChangesAsync(ct);
                return new WriteAttempt<T>.Saved(value);
            }
            catch (Exception exception) when (exception.IsWriteConflict())
            {
            }
        }

        return new WriteAttempt<T>.Conflicted();
    }
}
