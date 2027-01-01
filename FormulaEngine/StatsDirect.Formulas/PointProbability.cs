#nullable enable
using System;
using StatsDirect.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// The probability of one value of a count, by Catherine Loader's method (Fast and accurate computation of binomial
/// probabilities, 2000), which is the method R uses. The textbook form takes large logarithms from each other and
/// loses figures as the counts grow; here a probability is e to the power of terms that are each small. The count
/// need not be whole: the densities of the gamma and beta distributions are probabilities of this kind at a count
/// that is not.
/// </summary>
internal static class PointProbability
{
    const double LogTwoPi = 1.8378770664093454836, TwoPi = 6.283185307179586476925, LeastNormal = 2.2250738585072014e-308;

    /// <summary>
    /// log(n!) less Stirling's approximation of it, log(sqrt(2 pi n) (n / e)^n). From 16 up by the series in 1 / n.
    /// Below 16 from the next whole step up: the error at n is the error at n + 1 and (n + 1/2) log(1 + 1 / n) - 1.
    /// </summary>
    public static double StirlingError(double n)
    {
        double steps = 0;
        while (n < 16)
        {
            steps += (n + 0.5) * Base.log1p(1 / n) - 1;
            n += 1;
        }
        double v = 1 / n, t = v * v;
        return steps + v * (1.0 / 12 + t * (-1.0 / 360 + t * (1.0 / 1260 + t * (-1.0 / 1680 + t * (1.0 / 1188 + t * (-691.0 / 360360 + t * (1.0 / 156)))))));
    }

    /// <summary>x log(x / m) + m - x, by its series where x is near m and the plain form would cancel.</summary>
    public static double Deviance(double x, double m)
    {
        if (Math.Abs(x - m) < 0.1 * (x + m))
        {
            double v = (x - m) / (x + m), s = (x - m) * v;
            if (Math.Abs(s) < LeastNormal) return s;
            double term = 2 * x * v;
            v *= v;
            for (int j = 1; j < 1000; j++)
            {
                term *= v;
                double next = s + term / (2 * j + 1);
                if (next == s) return next;
                s = next;
            }
        }
        return x * Math.Log(x / m) + m - x;
    }

    /// <summary>
    /// A probability as e^log / over. Most are given as the double that is. Of a density that is one of them times or divided by a number,
    /// the probability alone may be too small for a double to hold in full where the density is not: it is worked out in one.
    /// </summary>
    public readonly struct Chance(double log, double over = 1)
    {
        public static readonly Chance None = new(double.NegativeInfinity), Certain = new(0);

        public double Value => Math.Exp(log) / over;

        /// <summary>
        /// The probability times one number and divided by another. In doubles, and where one of these steps leaves too little for a double
        /// to hold in full, with a power of two kept apart until the last (Codex, 30 December 2026).
        /// </summary>
        public double Times(double times, double by = 1)
        {
            double e = Math.Exp(log), chance = e / over, product = chance * times;
            return Math.Min(Math.Min(e, chance), product) >= LeastNormal || double.IsNegativeInfinity(log) ? product / by : (Far.Exp(log) / over * times / by).Value;
        }
    }

    /// <summary>The probability of x for a Poisson count of mean m.</summary>
    public static double Poisson(double x, double m) => PoissonAt(x, m).Value;

    public static Chance PoissonAt(double x, double m)
    {
        if (m == 0) return x == 0 ? Chance.Certain : Chance.None;
        if (x < 0 || double.IsInfinity(m)) return Chance.None;
        if (x <= m * LeastNormal) return new(-m);
        if (m < x * LeastNormal) return double.IsInfinity(x) ? Chance.None : new(-m + x * Math.Log(m) - PDF.alogam(x + 1));
        return new(-StirlingError(x) - Deviance(x, m), Math.Sqrt(TwoPi * x));
    }

    /// <summary>
    /// The probability of x successes in n trials of probability p each. q is 1 - p, given beside it so that neither
    /// has lost figures to the subtraction.
    /// </summary>
    public static double Binomial(double x, double n, double p, double q) => BinomialAt(x, n, p, q).Value;

    public static Chance BinomialAt(double x, double n, double p, double q) => x < 0 || x > n ? Chance.None : Parts(x, n - x, p, q);

    /// <summary>The same with the successes and the failures given: for the density of the beta distribution one of them may be far less than the other, and would lose its figures in their sum.</summary>
    public static Chance Parts(double x, double rest, double p, double q)
    {
        double n = x + rest;
        if (p == 0) return x == 0 ? Chance.Certain : Chance.None;
        if (q == 0) return rest == 0 ? Chance.Certain : Chance.None;
        if (x == 0) return n == 0 ? Chance.Certain : new(p < 0.1 ? -Deviance(n, n * q) - n * p : n * Math.Log(q));
        if (rest == 0) return new(q < 0.1 ? -Deviance(n, n * p) - n * q : n * Math.Log(p));
        double exponent = StirlingError(n) - StirlingError(x) - StirlingError(rest) - Deviance(x, n * p) - Deviance(rest, n * q);
        return new(exponent - 0.5 * (LogTwoPi + Math.Log(x) + (x < rest ? Base.log1p(-x / n) : Math.Log(rest / n))));
    }
}
