namespace TripleBackend.Services;

/// <summary>
/// One player's standing. The deviation is how unsure the system is about the rating, and the
/// volatility is how erratic their results have been; both matter as much as the rating itself,
/// which is why they travel together rather than as three loose numbers.
/// </summary>
public readonly record struct Rating(double Value, double Deviation, double Volatility)
{
    /// <summary>What a player starts with, before they have played anything.</summary>
    public static Rating Unrated =>
        new(Glicko2.DefaultRating, Glicko2.DefaultDeviation, Glicko2.DefaultVolatility);
}

/// <summary>One finished series against one opponent. Score is 1, 0.5 or 0.</summary>
public readonly record struct RatingResult(Rating Opponent, double Score);

/// <summary>
/// Glicko-2, as published by Mark Glickman. Pure and free of the hub, the match and EF for the
/// same reason <see cref="MoveClock"/> is: the arithmetic is the part worth pinning down in
/// tests, and it cannot be pinned down through a database.
///
/// The system works on the gap between what it expected and what happened. Two equally rated
/// players drawing produces no movement at all, because a draw is exactly what was expected;
/// the same draw between 1700 and 1400 moves both, because it was not.
///
/// Scores are 1 / 0.5 / 0 and nothing else. Margin of victory is deliberately not fed in: the
/// model calibrates the expected score against the rating gap, and partial scores shift that
/// calibration. How many games a series was won by is recorded separately, as a statistic.
/// </summary>
public static class Glicko2
{
    public const double DefaultRating = 1500.0;
    public const double DefaultDeviation = 350.0;
    public const double DefaultVolatility = 0.06;

    /// <summary>
    /// Constrains how much the volatility may move in one step. Glickman suggests 0.3–1.2 for
    /// chess; this game is far more luck-heavy — a single series turns on which cards were
    /// dealt — so it sits at the bottom of that range. A higher value lets one badly dealt
    /// series convince the system a player has become erratic.
    /// </summary>
    public const double DefaultTau = 0.3;

    /// <summary>Glicko-2 works in its own scale; ratings are converted in and back out.</summary>
    private const double Scale = 173.7178;

    private const double Convergence = 1e-6;

    /// <summary>
    /// Probability that the first player scores against the second. Exposed because it is the
    /// number that explains a rating change — the same draw is worth nothing between equals
    /// and costs a favourite several points.
    /// </summary>
    public static double ExpectedScore(Rating player, Rating opponent) =>
        E((player.Value - DefaultRating) / Scale,
          (opponent.Value - DefaultRating) / Scale,
          opponent.Deviation / Scale);

    /// <summary>One series against one opponent, which is how this game uses it.</summary>
    public static Rating Update(Rating player, Rating opponent, double score, double tau = DefaultTau) =>
        Update(player, [new RatingResult(opponent, score)], tau);

    /// <summary>
    /// The general form: several results in one rating period. This game closes a series at a
    /// time and so passes one, but the multi-result form is what Glickman's worked example
    /// uses, and being able to run that example is what proves this implementation right.
    /// </summary>
    public static Rating Update(Rating player, ReadOnlySpan<RatingResult> results, double tau = DefaultTau)
    {
        // No games played is not "nothing happened": certainty decays with time, so the
        // deviation grows instead.
        if (results.Length == 0) return Decay(player);

        double mu = (player.Value - DefaultRating) / Scale;
        double phi = player.Deviation / Scale;

        double vInverse = 0.0;
        double weighted = 0.0;

        foreach (var result in results)
        {
            double muJ = (result.Opponent.Value - DefaultRating) / Scale;
            double phiJ = result.Opponent.Deviation / Scale;

            double g = G(phiJ);
            double e = E(mu, muJ, phiJ);

            vInverse += g * g * e * (1.0 - e);
            weighted += g * (result.Score - e);
        }

        double v = 1.0 / vInverse;
        double delta = v * weighted;

        double volatility = SolveVolatility(phi, v, delta, player.Volatility, tau);

        double phiStar = Math.Sqrt(phi * phi + volatility * volatility);
        double newPhi = 1.0 / Math.Sqrt(1.0 / (phiStar * phiStar) + 1.0 / v);
        double newMu = mu + newPhi * newPhi * weighted;

        return new Rating(newMu * Scale + DefaultRating, newPhi * Scale, volatility);
    }

    /// <summary>
    /// What a rating period without any games does: the rating stands, the deviation grows.
    /// Capped at the starting deviation, because past that the system knows nothing about the
    /// player anyway and an unbounded value would only make the next result swing wildly.
    /// </summary>
    public static Rating Decay(Rating player)
    {
        double phi = player.Deviation / Scale;
        double grown = Math.Sqrt(phi * phi + player.Volatility * player.Volatility) * Scale;

        return player with { Deviation = Math.Min(grown, DefaultDeviation) };
    }

    /// <summary>
    /// Weight of an opponent's result: the less certain their own rating, the less their
    /// result says about ours.
    /// </summary>
    private static double G(double phi) => 1.0 / Math.Sqrt(1.0 + 3.0 * phi * phi / (Math.PI * Math.PI));

    private static double E(double mu, double muJ, double phiJ) =>
        1.0 / (1.0 + Math.Exp(-G(phiJ) * (mu - muJ)));

    /// <summary>
    /// Finds the new volatility, the one part of Glicko-2 with no closed form. Illinois
    /// variant of regula falsi, as in Glickman's paper: it keeps the root bracketed, so it
    /// cannot walk off the way a plain Newton step can.
    /// </summary>
    private static double SolveVolatility(double phi, double v, double delta, double volatility, double tau)
    {
        double a = Math.Log(volatility * volatility);
        double deltaSquared = delta * delta;
        double phiSquared = phi * phi;

        double F(double x)
        {
            double ex = Math.Exp(x);
            double sum = phiSquared + v + ex;

            return ex * (deltaSquared - phiSquared - v - ex) / (2.0 * sum * sum) - (x - a) / (tau * tau);
        }

        double lower = a;
        double upper;

        if (deltaSquared > phiSquared + v)
        {
            upper = Math.Log(deltaSquared - phiSquared - v);
        }
        else
        {
            // Step away from a until the function turns, which brackets the root from below.
            int k = 1;
            while (F(a - k * tau) < 0) k++;
            upper = a - k * tau;
        }

        double fLower = F(lower);
        double fUpper = F(upper);

        while (Math.Abs(upper - lower) > Convergence)
        {
            double next = lower + (lower - upper) * fLower / (fUpper - fLower);
            double fNext = F(next);

            if (fNext * fUpper <= 0)
            {
                lower = upper;
                fLower = fUpper;
            }
            else
            {
                // Illinois: halving the retained endpoint stops the same side being kept
                // over and over, which is what makes plain regula falsi crawl.
                fLower /= 2.0;
            }

            upper = next;
            fUpper = fNext;
        }

        return Math.Exp(lower / 2.0);
    }
}
