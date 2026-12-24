namespace TripleBackend.Services;

/// <summary>
/// Pairs players who have been kept waiting only by a block, once the grace period is up.
///
/// The other half of the block rule. Join holds a blocked pair back so that somebody else has
/// a chance to turn up; without something coming back to them, two players who blocked each
/// other and were the only ones queued would wait forever -- which is exactly what the soft
/// rule exists to prevent. Nothing a waiting client does would retry it either: a queued client
/// joins once and then only listens for MatchFound.
///
/// A sweep rather than a timer per waiting player, for the reason the move clock is one: at
/// this scale the scan is trivial, and there is no timer to leak when someone leaves the queue.
/// </summary>
public sealed class QueueSweepService(
    IMatchmakingService matchmaking,
    IServiceScopeFactory scopes,
    ILogger<QueueSweepService> logger) : BackgroundService
{
    /// <summary>
    /// A blocked pair is paired within this much of the grace running out -- ten seconds become
    /// at most eleven. Finer would buy nothing a waiting player can feel.
    /// </summary>
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Queue sweep started ({Interval}s, grace {Grace}s)",
            SweepInterval.TotalSeconds, MatchmakingService.BlockedPairGrace.TotalSeconds);

        using var timer = new PeriodicTimer(SweepInterval);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var made = matchmaking.PairWaiting();
                if (made.Count == 0) continue;

                // A scope per sweep that made something, not per tick: the starter reads
                // friendships and blocks, which live in the scoped database context, and almost
                // every tick makes nothing.
                using var scope = scopes.CreateScope();
                var starter = scope.ServiceProvider.GetRequiredService<IMatchStarter>();

                foreach (var match in made)
                {
                    try
                    {
                        await starter.StartAsync(match, stoppingToken);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // The match is built and both players are out of the queue, so leaving it
                        // half started would strand them in a match nobody is playing. Ended
                        // instead: their button still reads waiting, a press takes it back to
                        // multiplayer, and the next press queues them again.
                        logger.LogError(ex, "Starting swept match {MatchId} failed", match.Id);
                        matchmaking.EndMatch(match);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                // One bad sweep must not stop every later one.
                logger.LogError(ex, "Queue sweep failed");
            }
        }
    }
}
