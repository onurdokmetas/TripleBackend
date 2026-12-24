using Microsoft.AspNetCore.SignalR;
using TripleBackend.Authorization;

namespace TripleBackend.Hubs;

/// <summary>
/// Tells SignalR which player a connection belongs to, so a message can be addressed to a
/// person rather than a socket — which is what an invitation needs: the friend being invited
/// may have the game open on two devices, and either is a fine place for it to arrive.
///
/// Needed because the default provider reads ClaimTypes.NameIdentifier, and this service turns
/// inbound claim mapping off to keep "sub" as "sub". Without it Clients.User(...) addresses
/// nobody, silently.
/// </summary>
public sealed class SubjectUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) =>
        connection.User?.GetUserId()?.ToString();
}
