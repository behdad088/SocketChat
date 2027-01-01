using System.Net.Sockets;
using Marten;
using Marten.Services;
using Npgsql;

namespace Chat.API.IntegrationTests.Infrastructure;

// Marten calls the session logger right before each command, so throwing there fails the command as an unreachable
// Postgres would, without touching the real database.
public sealed class DatabaseFaultLogger(ChatFaults faults) : IMartenLogger, IMartenSessionLogger
{
    public IMartenSessionLogger StartSession(IQuerySession session) => this;

    public void SchemaChange(string sql)
    {
    }

    public void OnBeforeExecute(NpgsqlCommand command) => ThrowIfDown(command.CommandText);

    public void OnBeforeExecute(NpgsqlBatch batch) =>
        ThrowIfDown(string.Join(";", batch.BatchCommands.Cast<NpgsqlBatchCommand>().Select(command => command.CommandText)));

    public void LogSuccess(NpgsqlCommand command)
    {
    }

    public void LogSuccess(NpgsqlBatch batch)
    {
    }

    public void LogFailure(NpgsqlCommand command, Exception ex)
    {
    }

    public void LogFailure(NpgsqlBatch batch, Exception ex)
    {
    }

    public void LogFailure(Exception ex, string message)
    {
    }

    public void RecordSavedChanges(IDocumentSession session, IChangeSet commit)
    {
    }

    private void ThrowIfDown(string sql)
    {
        if (!faults.DatabaseFails)
            return;

        faults.RecordRefusedCommand(sql);
        throw new NpgsqlException("test", new SocketException((int)SocketError.ConnectionRefused));
    }
}
