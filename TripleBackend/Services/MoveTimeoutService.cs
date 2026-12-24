namespace TripleBackend.Services;

/// <summary>
/// Sweeps live matches and plays a random card for whoever let the clock run out, and ends the
/// match for whoever has been away too long (see Absence).
/// A single sweep is used rather than a timer per match: at this scale the scan is
/// trivial, and there is no per-match timer to leak when a player disconnects.
/// </summary>
public sealed class MoveTimeoutService(
    IMatchmakingService matchmaking,
    IMatchFlowService flow,
    ILogger<MoveTimeoutService> logger) : BackgroundService
{
    /// <summary>
    /// Fine enough that the card lands within a blink of the countdown reaching zero,
    /// coarse enough to be free.
    /// </summary>
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMilliseconds(250);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Move timeout sweep started ({Interval}ms)", SweepInterval.TotalMilliseconds);

        using var timer = new PeriodicTimer(SweepInterval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var now = DateTimeOffset.UtcNow;

                foreach (var match in matchmaking.ActiveMatches())
                {
                    // Before the clock: a player gone too long loses the match, and playing a
                    // card for them first would only be a move in a match that is over.
                    await flow.CheckAbsenceAsync(match, now);

                    if (match.MoveDeadline > now) continue;

                    // ApplyTimeoutAsync re-checks the deadline under the match lock, so a
                    // move that arrives right now still wins the race.
                    await flow.ApplyTimeoutAsync(match);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                // One bad match must not kill the sweep for every other match.
                logger.LogError(ex, "Move timeout sweep failed");
            }
        }
    }
}
