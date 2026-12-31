using System.Collections.Concurrent;
using Chat.Storage.Commands;
using Marten;

namespace Chat.EventProcessor.IntegrationTests.Infrastructure;

public sealed class PersistFaults
{
    private readonly ConcurrentDictionary<string, int> _failures = new();
    private readonly ConcurrentDictionary<string, byte> _broken = new();
    private readonly ConcurrentDictionary<string, byte> _conflicts = new();

    public void FailTimes(string messageId, int times) => _failures[messageId] = times;

    public void FailUnexpectedly(string messageId) => _broken[messageId] = 0;

    // Saves the same message from another session after the consumer's PersistMessage has run and before it
    // saves, so the consumer's SaveChangesAsync fails with DocumentAlreadyExistsException.
    public void ConflictOnce(string messageId) => _conflicts[messageId] = 0;

    public PersistMessage Wrap(PersistMessage persist, IDocumentStore store) => async (session, parameters, ct) =>
    {
        if (_failures.TryGetValue(parameters.MessageId, out var remaining) && remaining > 0)
        {
            _failures[parameters.MessageId] = remaining - 1;
            throw new TimeoutException("test");
        }

        if (_broken.ContainsKey(parameters.MessageId))
            throw new InvalidOperationException("test");

        var result = await persist(session, parameters, ct);
        if (_conflicts.TryRemove(parameters.MessageId, out _))
        {
            await using var other = store.LightweightSession();
            await persist(other, parameters, ct);
            await other.SaveChangesAsync(ct);
        }

        return result;
    };
}
