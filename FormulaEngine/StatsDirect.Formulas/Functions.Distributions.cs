#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using StatsDirect.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// The probability functions. Every tail area and quantile comes from StatsDirect's own numerical routines, the ones
/// its statistical procedures use, so that a worksheet formula and an analysis give the same figure.
/// </summary>
internal static partial class FunctionTable
{
    const double LogRootTwoPi = 0.91893853320467274178;

    /// <summary>A count as Excel takes it: the whole number.</summary>
    static double WholeCount(double given)
    {
        double count = Math.Floor(given);
        EvalContext.Now?.Cut(count);
        return count;
    }

    /// <summary>Degrees of freedom as Excel takes them: the whole number, and at least one.</summary>
    static bool Df(double given, out double df)
    {
        df = WholeCount(given);
        return df >= 1 && df <= 1e10;
    }

    static bool Flag(in Value v, out bool flag, out Value error)
    {
        if (v.IsError) { flag = false; error = v; return false; }
        if (Truth(v, out flag)) { error = default; return true; }
        error = VALUE;
        return false;
    }

    /// <summary>
    /// A number as Excel gives it, #NUM! where it is none. With <paramref name="above"/> it is one that is not 0, as the chance of what may
    /// happen: where the double is 0 the chance is less than any that a double holds, and that 0 is for viewing only (Value.NotNothing).
    /// </summary>
    static Value Finite(double x, bool above = false) => above ? Value.NotNothing(x) : Value.Result(x);

    /// <summary>How many standard deviations x is from the mean, where the difference itself may be too large for a double.</summary>
    static double Deviations(double x, double mean, double sd)
    {
        double from = x - mean;
        return double.IsFinite(from) ? Value.Kept(from / sd, from) : (x / 2 - mean / 2) / (sd / 2);
    }

    /// <summary>
    /// What an answer is worked out from, such as x / scale. One that is too small for a double to hold in full has lost figures, and the
    /// answer them too, though it may be of any size itself: the square root of a chance, a quantile times its scale. It is for viewing only
    /// (<paramref name="nothing"/>: the step is 0 itself, and that is right).
    /// </summary>
    static double Held(double step, bool nothing = false)
    {
        if (Math.Abs(step) < Value.SmallestKept && !(step == 0 && nothing)) Value.Unsure++;
        return step;
    }

    /// <summary>x as a share of a number.</summary>
    static double Share(double x, double of) => Held(x / of, nothing: x == 0);

    /// <summary>An F ratio of which d1 x / d2, or one over it, can be held in full: the routines go by these.</summary>
    static double Ratio(double x, double d1, double d2)
    {
        Share(x, d2 / d1);
        Share(d2 / d1, x);
        return x;
    }

    /// <summary>The normal density of a number of standard deviations, as a chance that may have to be divided by the standard deviation.</summary>
    static PointProbability.Chance NormalAt(double z, double over = 1) => new(-0.5 * z * z - LogRootTwoPi, over);

    static double NormalDensity(double z) => NormalAt(z).Value;

    /// <summary>
    /// The chance of a count up to k in n trials, each of chance p strictly between 0 and 1. It comes from the
    /// incomplete beta function, which gives a tail without taking the other from 1 and in the same time however many
    /// the trials. Against exact arithmetic (Tests/exact-binomial.py) it is right to a few parts in 10^15 thousands of
    /// counts from the most probable one, where StatsDirect's sum outwards from that count has carried the rounding of
    /// p / (1 - p) once for every count: 2 parts in 10^13 in two million trials. That sum is kept for the case in
    /// which the beta function gives nothing.
    /// </summary>
    static double BinomialUpTo(double n, double p, double k)
    {
        if (k < 0) return 0;
        if (k >= n) return 1;
        double chance = PDF.betain(1 - p, p, n - k, k + 1, out int fault);
        if (fault == 0 && !double.IsNaN(chance)) return chance;
        PDF.BinomialTails((long)n, p, (long)k, out chance, out _, out _, out _);
        return chance;
    }

    /// <summary>The chance of a count from k upwards: the other tail, from the same function with its two sides changed over.</summary>
    static double BinomialFrom(double n, double p, double k)
    {
        if (k <= 0) return 1;
        if (k > n) return 0;
        double chance = PDF.betain(p, 1 - p, k, n - k + 1, out int fault);
        if (fault == 0 && !double.IsNaN(chance)) return chance;
        PDF.BinomialTails((long)n, p, (long)k, out _, out chance, out _, out _);
        return chance;
    }

    // The densities below are worked out as R works them out, from PointProbability. The textbook forms, which take
    // the logarithms of large gamma functions from each other, lose a figure for every factor of ten in the degrees
    // of freedom: at a million degrees of freedom they were right to nine figures.

    static double TDensity(double x, double df)
    {
        const double rootTwoPiInverse = 0.39894228040143267794;
        double t = -PointProbability.Deviance(df / 2, (df + 1) / 2) + PointProbability.StirlingError((df + 1) / 2) - PointProbability.StirlingError(df / 2);
        double share = x * x / df;
        if (share > 1 / 2.220446049250313e-16)
            return Math.Exp(t - df * (Math.Log(Math.Abs(x)) - Math.Log(df) / 2)) * rootTwoPiInverse * Math.Sqrt(df) / Math.Abs(x);
        double halfLog, u;
        if (share > 0.2)
        {
            halfLog = Math.Log(1 + share) / 2;
            u = df * halfLog;
        }
        else
        {
            halfLog = Base.log1p(share) / 2;
            u = -PointProbability.Deviance(df / 2, (df + x * x) / 2) + x * x / 2;
        }
        return Math.Exp(t - u) * rootTwoPiInverse * Math.Exp(-halfLog);
    }

    /// <summary>The gamma density above nothing.</summary>
    static double GammaDensity(double x, double shape, double scale) =>
        shape < 1 ? PointProbability.PoissonAt(shape, Share(x, scale)).Times(shape, x) : PointProbability.PoissonAt(shape - 1, Share(x, scale)).Times(1, scale);

    static double ChiDensity(double x, double df)
    {
        if (x == 0) return df < 2 ? double.PositiveInfinity : df == 2 ? 0.5 : 0;
        return GammaDensity(x, df / 2, 2);
    }

    static double FDensity(double x, double d1, double d2)
    {
        if (x == 0) return d1 < 2 ? double.PositiveInfinity : d1 == 2 ? 1 : 0;
        double f = 1 / (d2 + x * d1), q = d2 * f, p = x * d1 * f;
        if (f == 0) return 0;       // x is above 1E298, and the density less than any double
        return d1 >= 2 ? PointProbability.BinomialAt((d1 - 2) / 2, (d1 + d2 - 2) / 2, p, q).Times(d1 * q / 2)
                       : PointProbability.BinomialAt(d1 / 2, (d1 + d2) / 2, p, q).Times(d1 * d1 * q / (2 * p * (d1 + d2)));
    }

    static void RegisterDistributions()
    {
        // ---- normal ----
        Reg("NORM.S.DIST", 2, 2, Each(v =>
        {
            if (!ToNum(v[0], out double z, out var e) || !Flag(v[1], out bool cumulative, out e)) return e;
            return Finite(cumulative ? PDF.alnorm(z) : NormalDensity(z), above: true);
        }));
        Reg("NORMSDIST", 1, 1, F1(z => Finite(PDF.alnorm(z), above: true)));
        Reg("NORM.DIST|NORMDIST", 4, 4, Each(v =>
        {
            if (!ToNum(v[0], out double x, out var e) || !ToNum(v[1], out double mean, out e) || !ToNum(v[2], out double sd, out e) || !Flag(v[3], out bool cumulative, out e)) return e;
            if (sd <= 0) return NUM;
            double z = Deviations(x, mean, sd);
            return Finite(cumulative ? PDF.alnorm(z) : NormalAt(z).Times(1, sd), above: true);
        }));
        Reg("NORM.S.INV|NORMSINV", 1, 1, F1(p => p <= 0 || p >= 1 ? NUM : Finite(PDF.gauinv(p))));
        Reg("NORM.INV|NORMINV", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double p, out var e) || !ToNum(v[1], out double mean, out e) || !ToNum(v[2], out double sd, out e)) return e;
            if (p <= 0 || p >= 1 || sd <= 0) return NUM;
            double from = sd * PDF.gauinv(p), x = mean + from;
            return Finite(mean == 0 || from == 0 ? x : Remains(x, mean));
        }));
        Reg("CONFIDENCE.NORM|CONFIDENCE", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double alpha, out var e) || !ToNum(v[1], out double sd, out e) || !ToNum(v[2], out double size, out e)) return e;
            double n = WholeCount(size);
            if (alpha <= 0 || alpha >= 1 || sd <= 0 || n < 1) return NUM;
            return Finite(-PDF.gauinv(alpha / 2) * sd / Math.Sqrt(n), above: true);
        }));
        Reg("CONFIDENCE.T", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double alpha, out var e) || !ToNum(v[1], out double sd, out e) || !ToNum(v[2], out double size, out e)) return e;
            double n = WholeCount(size);
            if (alpha <= 0 || alpha >= 1 || sd <= 0 || n < 1) return NUM;
            if (n == 1) return DIV0;
            if (!Df(n - 1, out _)) return NUM;
            return Finite(PDF.tfromp2(alpha, n - 1) * sd / Math.Sqrt(n), above: true);
        }));

        // ---- Student's t ----
        Reg("T.DIST", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double x, out var e) || !ToNum(v[1], out double given, out e) || !Flag(v[2], out bool cumulative, out e)) return e;
            if (!Df(given, out double df)) return df == 0 && !cumulative ? DIV0 : NUM;
            return Finite(cumulative ? PDF.TProbability(x, df, lowerTail: true) : TDensity(x, df), above: true);
        }));
        Reg("T.DIST.RT", 2, 2, F2((x, given) => Df(given, out double df) ? Finite(PDF.TProbability(x, df), above: true) : NUM));
        Reg("T.DIST.2T", 2, 2, F2((x, given) => x < 0 || !Df(given, out double df) ? NUM : Finite(2 * PDF.TProbability(x, df), above: true)));
        Reg("TDIST", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double x, out var e) || !ToNum(v[1], out double given, out e) || !ToNum(v[2], out double tails, out e)) return e;
            tails = Value.Whole(tails);
            if (x < 0 || !Df(given, out double df) || (tails != 1 && tails != 2)) return NUM;
            return Finite(tails * PDF.TProbability(x, df), above: true);
        }));
        Reg("T.INV", 2, 2, F2((p, given) => p <= 0 || p >= 1 || !Df(given, out double df) ? NUM : Finite(PDF.TQuantile(p, df, lowerTail: true))));
        Reg("T.INV.2T|TINV", 2, 2, F2((p, given) => p <= 0 || p > 1 || !Df(given, out double df) ? NUM : Finite(PDF.tfromp2(p, df), above: p < 1)));

        // ---- chi-square ----
        Reg("CHISQ.DIST", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double x, out var e) || !ToNum(v[1], out double given, out e) || !Flag(v[2], out bool cumulative, out e)) return e;
            if (x < 0 || !Df(given, out double df)) return NUM;
            return Finite(cumulative ? PDF.FProbability(x / df, df, double.PositiveInfinity, lowerTail: true) : ChiDensity(x, df), above: x > 0);
        }));
        Reg("CHISQ.DIST.RT|CHIDIST", 2, 2, F2((x, given) => x < 0 || !Df(given, out double df) ? NUM : Finite(PDF.chivalp(x, df), above: true)));
        Reg("CHISQ.INV", 2, 2, F2((p, given) =>
        {
            if (p < 0 || p >= 1 || !Df(given, out double df)) return NUM;
            double x = PDF.ppchi2(p, df, out int fault);
            return fault != 0 ? NUM : Finite(x, above: p > 0);
        }));
        Reg("CHISQ.INV.RT|CHIINV", 2, 2, F2((p, given) =>
        {
            if (p <= 0 || p > 1 || !Df(given, out double df)) return NUM;
            double x = PDF.ppchi2(p, df, true, out int fault);
            return fault != 0 ? NUM : Finite(x, above: p < 1);
        }));

        // ---- F ----
        Reg("F.DIST", 4, 4, Each(v =>
        {
            if (!ToNum(v[0], out double x, out var e) || !ToNum(v[1], out double g1, out e) || !ToNum(v[2], out double g2, out e) || !Flag(v[3], out bool cumulative, out e)) return e;
            if (x < 0 || !Df(g1, out double d1) || !Df(g2, out double d2)) return NUM;
            return Finite(cumulative ? PDF.FProbability(Ratio(x, d1, d2), d1, d2, lowerTail: true) : FDensity(Ratio(x, d1, d2), d1, d2), above: x > 0);
        }));
        Reg("F.DIST.RT|FDIST", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double x, out var e) || !ToNum(v[1], out double g1, out e) || !ToNum(v[2], out double g2, out e)) return e;
            if (x < 0 || !Df(g1, out double d1) || !Df(g2, out double d2)) return NUM;
            return Finite(PDF.FProbability(Ratio(x, d1, d2), d1, d2), above: true);
        }));
        Reg("F.INV", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double p, out var e) || !ToNum(v[1], out double g1, out e) || !ToNum(v[2], out double g2, out e)) return e;
            if (p < 0 || p >= 1 || !Df(g1, out double d1) || !Df(g2, out double d2)) return NUM;
            return Finite(Ratio(PDF.FQuantile(p, d1, d2, lowerTail: true), d1, d2), above: p > 0);
        }));
        Reg("F.INV.RT|FINV", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double p, out var e) || !ToNum(v[1], out double g1, out e) || !ToNum(v[2], out double g2, out e)) return e;
            if (p <= 0 || p > 1 || !Df(g1, out double d1) || !Df(g2, out double d2)) return NUM;
            return Finite(Ratio(PDF.FQuantile(p, d1, d2), d1, d2), above: p < 1);
        }));

        // ---- counts ----
        Reg("BINOM.DIST|BINOMDIST", 4, 4, Each(v =>
        {
            if (!ToNum(v[0], out double successes, out var e) || !ToNum(v[1], out double trials, out e) || !ToNum(v[2], out double p, out e) || !Flag(v[3], out bool cumulative, out e)) return e;
            double k = WholeCount(successes), n = WholeCount(trials);
            if (k < 0 || k > n || p < 0 || p > 1 || n > 1e15) return NUM;
            if (p == 0 || p == 1)
            {
                // One count is certain: none of the trials, or every one.
                double only = p == 0 ? 0 : n;
                return Value.Num(cumulative ? (k >= only ? 1 : 0) : (k == only ? 1 : 0));
            }
            return Finite(cumulative ? BinomialUpTo(Followed(n), p, k) : PointProbability.Binomial(k, n, p, 1 - p), above: true);
        }));
        Reg("POISSON.DIST|POISSON", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double events, out var e) || !ToNum(v[1], out double mean, out e) || !Flag(v[2], out bool cumulative, out e)) return e;
            double k = WholeCount(events);
            if (k < 0 || mean < 0 || k > 1e15) return NUM;
            return Finite(cumulative ? FunnelLimits.PoissonCdf((long)Followed(k), Followed(mean)) : PointProbability.Poisson(k, mean), above: mean > 0);
        }));
        Reg("EXPON.DIST|EXPONDIST", 3, 3, Each(v =>
        {
            if (!ToNum(v[0], out double x, out var e) || !ToNum(v[1], out double rate, out e) || !Flag(v[2], out bool cumulative, out e)) return e;
            if (x < 0 || rate <= 0) return NUM;
            // Not the framework's ExpM1, which is e^x - 1 worked out plainly and loses the figures close to nothing.
            return Finite(cumulative ? -Base.expm1(-rate * x) : new PointProbability.Chance(-rate * x).Times(rate), above: !cumulative || x > 0);
        }));
        Reg("GAMMALN|GAMMALN.PRECISE", 1, 1, F1(x => x <= 0 ? NUM : Finite(StatsDirect.Numerics.SpecialFunctions.MathSupport.LogGamma(x))));       // the later of StatsDirect's two: alogam loses figures near 1 and 2
    }
}
