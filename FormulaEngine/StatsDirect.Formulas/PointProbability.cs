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

    /// <summary>The probability of x for a Poisson count of mean m.</summary>
    public static double Poisson(double x, double m)
    {
        if (m == 0) return x == 0 ? 1 : 0;
        if (x < 0 || double.IsInfinity(m)) return 0;
        if (x <= m * LeastNormal) return Math.Exp(-m);
        if (m < x * LeastNormal) return double.IsInfinity(x) ? 0 : Math.Exp(-m + x * Math.Log(m) - PDF.alogam(x + 1));
        return Math.Exp(-StirlingError(x) - Deviance(x, m)) / Math.Sqrt(TwoPi * x);
    }

    /// <summary>
    /// The probability of x successes in n trials of probability p each. q is 1 - p, given beside it so that neither
    /// has lost figures to the subtraction.
    /// </summary>
    public static double Binomial(double x, double n, double p, double q) => x < 0 || x > n ? 0 : Parts(x, n - x, p, q);

    /// <summary>The same with the successes and the failures given: for the density of the beta distribution one of them may be far less than the other, and would lose its figures in their sum.</summary>
    public static double Parts(double x, double rest, double p, double q)
    {
        double n = x + rest;
        if (p == 0) return x == 0 ? 1 : 0;
        if (q == 0) return rest == 0 ? 1 : 0;
        if (x == 0) return n == 0 ? 1 : Math.Exp(p < 0.1 ? -Deviance(n, n * q) - n * p : n * Math.Log(q));
        if (rest == 0) return Math.Exp(q < 0.1 ? -Deviance(n, n * p) - n * q : n * Math.Log(p));
        double exponent = StirlingError(n) - StirlingError(x) - StirlingError(rest) - Deviance(x, n * p) - Deviance(rest, n * q);
        return Math.Exp(exponent - 0.5 * (LogTwoPi + Math.Log(x) + (x < rest ? Base.log1p(-x / n) : Math.Log(rest / n))));
    }
}
