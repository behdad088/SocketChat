namespace Chat.Api.Presence;

// Told of every connection that leaves: a disconnect on this instance, or the sweep expiring one whose instance died.
public interface IConnectionLossListener
{
    Task ConnectionLostAsync(PresenceConnection connection, CancellationToken ct);
}
