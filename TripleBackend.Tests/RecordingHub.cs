using Microsoft.AspNetCore.SignalR;
using TripleBackend.Hubs;
using TripleBackend.Services;

/// <summary>
/// A hub that only writes down what was sent. Real SignalR is not needed for any of this: what
/// the tests ask is which connection was told what, and that is exactly what this keeps.
///
/// Shared by the outcome and series tests, because both turn on the contents of MatchEnded.
/// </summary>
internal sealed class RecordingHubContext : IHubContext<GameHub>
{
    private readonly RecordingClients clients = new();

    public List<(string ConnectionId, MatchEnded? End)> Sent => clients.Sent;

    /// <summary>The last result sent to a given connection, or null if it was never told.</summary>
    public MatchEnded? LastTo(string connectionId) =>
        Sent.Where(s => s.ConnectionId == connectionId).Select(s => s.End).LastOrDefault();

    public IHubClients Clients => clients;

    public IGroupManager Groups => throw new NotSupportedException();
}

internal sealed class RecordingClients : IHubClients
{
    public List<(string ConnectionId, MatchEnded? End)> Sent { get; } = [];

    public IClientProxy Client(string connectionId) => new RecordingProxy(connectionId, Sent);

    public IClientProxy All => throw new NotSupportedException();
    public IClientProxy AllExcept(IReadOnlyList<string> excluded) => throw new NotSupportedException();
    public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();
    public IClientProxy Group(string groupName) => throw new NotSupportedException();
    public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();
    public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excluded) => throw new NotSupportedException();
    public IClientProxy User(string userId) => throw new NotSupportedException();
    public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
}

internal sealed class RecordingProxy(string connectionId, List<(string, MatchEnded?)> sent) : IClientProxy
{
    public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
    {
        // GameState comes through here too; only the results are worth counting.
        if (method == "MatchEnded" && args.Length > 0)
            sent.Add((connectionId, args[0] as MatchEnded));

        return Task.CompletedTask;
    }
}
