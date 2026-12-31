using System;

namespace TF.HyperfoldBotLeague;

/// <summary>A player's rating in Glicko-2 (Mark Glickman, "Example of the Glicko-2 system", 2013), one rating period a match, with the same constants
/// as the online Quick Play. A person starts at 0 (user, 30/12), on the scale where our ten bots are worth 1000 on average at 50 ms (31/12: no bot has a fixed rating). The deviation says how unsure the rating is: large at first, so the first matches move it most.</summary>
public readonly record struct Glicko(double Rating, double Deviation, double Volatility)
{
    /// <summary>Ratings twice as far apart as on the usual scale, around 1000 (user, 31/12: "il faut que les notes se dispersent un peu plus"): 800 points
    /// between two players make ten wins to one, not 400. The rule is the same; only its unit changes, the deviations with it.</summary>
    public const double Spread = 2;
    public const double StartRating = 0, StartDeviation = 350 * Spread, StartVolatility = 0.06, Tau = 0.5;
    /// <summary>A bot's rating is measured and does not move.</summary>
    public const double BotDeviation = 50 * Spread;
    const double Middle = 1000, Scale = 173.7178 * Spread, Close = 0.000001;
    public static Glicko New => new(StartRating, StartDeviation, StartVolatility);

    static double G(double phi) => 1 / Math.Sqrt(1 + 3 * phi * phi / (Math.PI * Math.PI));

    /// <summary>After these games, all of one period; a score is 1 won, 0.5 drawn, 0 lost.</summary>
    public Glicko After(params (double Rating, double Deviation, double Score)[] games)
    {
        if (games.Length == 0) return this;
        double mu = (Rating - Middle) / Scale, phi = Deviation / Scale, known = 0, better = 0;
        foreach (var (rating, deviation, score) in games)
        {
            double g = G(deviation / Scale), expected = 1 / (1 + Math.Exp(-g * (mu - (rating - Middle) / Scale)));
            known += g * g * expected * (1 - expected); better += g * (score - expected);
        }
        double v = 1 / known, delta = v * better, a = Math.Log(Volatility * Volatility);
        double F(double x)
        {
            double ex = Math.Exp(x), d = phi * phi + v + ex;
            return ex * (delta * delta - phi * phi - v - ex) / (2 * d * d) - (x - a) / (Tau * Tau);
        }
        double low = a, high;
        if (delta * delta > phi * phi + v) high = Math.Log(delta * delta - phi * phi - v);
        else { int k = 1; while (F(a - k * Tau) < 0) k++; high = a - k * Tau; }
        double fLow = F(low), fHigh = F(high);
        // Bounded: a save changed by hand must not hang the game.
        for (int n = 0; n < 200 && Math.Abs(high - low) > Close; n++)
        {
            double c = low + (low - high) * fLow / (fHigh - fLow), fc = F(c);
            if (fc * fHigh <= 0) { low = high; fLow = fHigh; } else fLow /= 2;
            high = c; fHigh = fc;
        }
        double sigma = Math.Exp(low / 2), star = Math.Sqrt(phi * phi + sigma * sigma), then = 1 / Math.Sqrt(1 / (star * star) + 1 / v);
        return new((mu + then * then * better) * Scale + Middle, then * Scale, sigma);
    }
}
