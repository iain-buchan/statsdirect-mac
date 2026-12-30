#nullable enable
using System;
using StatsDirect.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// More probability functions: beta, gamma, lognormal, Weibull, hypergeometric and negative binomial, the binomial's
/// inverse and range, the gamma and error functions. Tail areas and quantiles come from StatsDirect's own numerical
/// routines, densities from PointProbability. Where Excel's answer at an edge is not known for certain (two of its own
/// descriptions differ, or the description is silent and mathematics and the worksheet page give different answers),
/// the formula is not calculated. The README lists those edges under "Edges to ask Excel".
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>The largest count the functions of counts take: every whole number up to it is a number of its own.</summary>
    const double MostCounted = 1e15;

    /// <summary>
    /// An argument that may be left off the end, or out between commas, with its usual value. (An empty cell is the number 0.)
    /// </summary>
    static bool Later(Value[] v, FuncNode call, int index, double usual, out double x, out Value error)
    {
        if (Omitted(v, call, index)) { x = usual; error = default; return true; }
        return ToNum(v[index], out x, out error);
    }

    /// <summary>What a numerical routine gave: not calculated when it gave nothing.</summary>
    static Value Worked(double x, int fault = 0) => fault != 0 || double.IsNaN(x) ? NotCalculatedHere : Finite(x);

    static bool Three(Value[] v, out double a, out double b, out double c, out Value error)
    {
        b = c = 0;
        return ToNum(v[0], out a, out error) && ToNum(v[1], out b, out error) && ToNum(v[2], out c, out error);
    }

    /// <summary>The beta distribution on low to high, at x.</summary>
    static Value BetaAt(double x, double a, double b, bool cumulative, double low, double high)
    {
        if (a <= 0 || b <= 0 || low >= high || x < low || x > high) return NUM;
        // The two shares of the width are each worked out from their own end, so that neither has lost figures near
        // nothing; the larger is then made to fit the smaller exactly.
        double width = high - low, z = (x - low) / width, y = (high - x) / width;
        if (z <= y) y = 1 - z; else z = 1 - y;
        if (cumulative)
        {
            double p = PDF.betain(z, y, a, b, out int fault);
            return Worked(p, fault);
        }
        // At an end the density is without limit for a shape below 1 and nothing for a shape above 1. For a shape of
        // exactly 1 it is a number, but Excel has #NUM! on 0 to 1, and 0 between other limits, which is not the density.
        double ends = z == 0 ? a : y == 0 ? b : 0;
        if (ends > 0) return ends > 1 ? Value.Num(0) : ends < 1 || (low == 0 && high == 1) ? NUM : NotCalculatedHere;
        double density = a >= 1
            ? (b >= 1 ? (a + b - 1) * PointProbability.Parts(a - 1, b - 1, z, y) : b / y * PointProbability.Parts(a - 1, b, z, y))
            : (b >= 1 ? a / z * PointProbability.Parts(a, b - 1, z, y) : a * b / ((a + b) * z * y) * PointProbability.Parts(a, b, z, y));
        return Finite(density / width);
    }

    static Value LogNormalAt(double x, double mean, double sd, bool cumulative)
    {
        if (x <= 0 || sd <= 0) return NUM;
        double z = (Math.Log(x) - mean) / sd;
        return Finite(cumulative ? PDF.alnorm(z) : NormalDensity(z) / (x * sd));
    }

    /// <summary>
    /// A count of successes in a sample taken without putting back. For counts that cannot happen the chance is 0, and that
    /// of so many or fewer 0 or 1, as Excel has it (its description says #NUM!).
    /// </summary>
    static Value Hypergeometric(double sampleSuccesses, double sample, double populationSuccesses, double population, bool cumulative)
    {
        if (sampleSuccesses < 0 || sample < 0 || populationSuccesses < 0 || population < 0) return NUM;
        double k = Math.Floor(sampleSuccesses), n = Math.Floor(sample), K = Math.Floor(populationSuccesses), N = Math.Floor(population);
        if (n > N || K > N) return NUM;
        double first = Math.Max(0, n - (N - K)), last = Math.Min(n, K);
        if (k < first || k > last) return Value.Num(cumulative && k > last ? 1 : 0);
        if (first == last) return Value.Num(1);
        if (N > MostCounted) return NotCalculatedHere;
        DiscreteTails.Sum((long)first, (long)last, (long)Math.Floor((n + 1) * (K + 1) / (N + 2)), (long)k,
            j => (K - j) * (n - j) / ((j + 1.0) * (N - K - n + j + 1.0)), j => j * (N - K - n + j) / ((K - j + 1.0) * (n - j + 1.0)),
            out double lower, out _, out double point, out _);
        return Finite(cumulative ? lower : point);
    }

    /// <summary>Failures before a number of successes. A probability of exactly 0 or 1 is #NUM! in Excel, though its description allows it.</summary>
    static Value NegativeBinomial(double failuresGiven, double successesGiven, double p, bool cumulative)
    {
        if (failuresGiven < 0 || successesGiven < 1 || p <= 0 || p >= 1) return NUM;
        double failures = Math.Floor(failuresGiven), successes = Math.Floor(successesGiven);
        if (failures + successes > MostCounted) return NotCalculatedHere;
        if (!cumulative) return Finite(successes / (successes + failures) * PointProbability.Binomial(successes, successes + failures, p, 1 - p));
        double lower = PDF.betain(p, 1 - p, successes, failures + 1, out int fault);
        return Worked(lower, fault);
    }

    /// <summary>The chance that a binomial count lies from s to s2, both included.</summary>
    static double BinomialBetween(long n, double p, long s, long s2)
    {
        if (p == 0) return s == 0 ? 1 : 0;
        if (p == 1) return s2 == n ? 1 : 0;
        if (s == 0 && s2 == n) return 1;
        long mode = (long)Math.Floor((n + 1.0) * p);
        if (s2 - s < 1000)
        {
            // Few counts: their probabilities added, from the one nearest the most probable outwards.
            long start = Math.Max(s, Math.Min(s2, mode));
            double at = PointProbability.Binomial(start, n, p, 1 - p);
            double odds = p / (1 - p), below = 0, above = 0, term = at;
            for (long j = start; j > s; j--) { term *= j / (n - j + 1.0) / odds; below += term; }
            term = at;
            for (long j = start; j < s2; j++) { term *= (n - j) / (j + 1.0) * odds; above += term; }
            return at + below + above;
        }
        // Many counts: from the tails, each of which comes whole from the beta function. On one side of the most
        // probable count the two tails on that side are taken from each other; across it, both from 1.
        if (s2 < mode) return BinomialUpTo(n, p, s2) - BinomialUpTo(n, p, s - 1);
        if (s > mode) return BinomialFrom(n, p, s) - BinomialFrom(n, p, s2 + 1);
        return 1 - BinomialUpTo(n, p, s - 1) - BinomialFrom(n, p, s2 + 1);
    }

    /// <summary>
    /// erf(to) - erf(from), from whichever of erf and its complement loses less. Of two limits close together both give nearly the same, and
    /// their difference loses the figures that they share: there the curve itself is added up between them, by Gauss's rule of ten points.
    /// </summary>
    static double ErrorFunctionBetween(double from, double to)
    {
        if (from > to) return -ErrorFunctionBetween(to, from);
        if (to <= 0) return ErrorFunctionBetween(-to, -from);
        var (more, less) = from >= 0.5 ? (PDF.derfc(from), PDF.derfc(to)) : (PDF.derf(to), PDF.derf(from));
        if (!(more - less < more / 8) || from == to) return more - less;
        double half = (to - from) / 2, middle = from + half, sum = 0;
        for (int i = 0; i < GaussAt.Length; i++) sum += GaussWeight[i] * (Bell(middle - half * GaussAt[i]) + Bell(middle + half * GaussAt[i]));
        return 2 / Math.Sqrt(Math.PI) * half * sum;

        static double Bell(double x)
        {
            double square = x * x;
            return Math.Exp(-square) * (1 - Math.FusedMultiplyAdd(x, x, -square));
        }
    }

    static readonly double[] GaussAt = [0.1488743389816312, 0.4333953941292472, 0.6794095682990244, 0.8650633666889845, 0.9739065285171717];
    static readonly double[] GaussWeight = [0.2955242247147529, 0.2692667193099963, 0.2190863625159820, 0.1494513491505806, 0.0666713443086881];

    static void RegisterMoreDistributions()
    {
        // ---- beta ----
        Reg("BETA.DIST", 4, 6, EachOf((v, call) =>
        {
            if (!Three(v, out double x, out double a, out double b, out var e) || !Flag(v[3], out bool cumulative, out e)
                || !Later(v, call, 4, 0, out double low, out e) || !Later(v, call, 5, 1, out double high, out e)) return e;
            return BetaAt(x, a, b, cumulative, low, high);
        }));
        Reg("BETADIST", 3, 5, EachOf((v, call) =>
        {
            if (!Three(v, out double x, out double a, out double b, out var e) || !Later(v, call, 3, 0, out double low, out e) || !Later(v, call, 4, 1, out double high, out e)) return e;
            return BetaAt(x, a, b, true, low, high);
        }));
        Reg("BETA.INV|BETAINV", 3, 5, EachOf((v, call) =>
        {
            if (!Three(v, out double p, out double a, out double b, out var e) || !Later(v, call, 3, 0, out double low, out e) || !Later(v, call, 4, 1, out double high, out e)) return e;
            // A probability of exactly 1 is #NUM! in Excel, though its description allows it.
            if (a <= 0 || b <= 0 || p <= 0 || p >= 1 || low >= high) return NUM;
            double z = PDF.xinbta(a, b, p, out int fault);
            return Worked(low + z * (high - low), fault);
        }));

        // ---- gamma ----
        Reg("GAMMA.DIST|GAMMADIST", 4, 4, Each(v =>
        {
            if (!Three(v, out double x, out double shape, out double scale, out var e) || !Flag(v[3], out bool cumulative, out e)) return e;
            if (x < 0 || shape <= 0 || scale <= 0) return NUM;
            if (cumulative)
            {
                double p = PDF.gammad(x / scale, shape, out int fault);
                return Worked(p, fault);
            }
            // At nothing: without limit for a shape below 1, nothing above 1; at exactly 1 it is 1 / scale, and #NUM! in Excel.
            if (x == 0) return shape <= 1 ? NUM : Value.Num(0);
            return Finite(GammaDensity(x, shape, scale));
        }));
        Reg("GAMMA.INV|GAMMAINV", 3, 3, Each(v =>
        {
            if (!Three(v, out double p, out double shape, out double scale, out var e)) return e;
            if (p < 0 || p >= 1 || shape <= 0 || scale <= 0) return NUM;
            if (p == 0) return Value.Num(0);
            double x = PDF.ppchi2(p, 2 * shape, out int fault);
            return Worked(x / 2 * scale, fault);
        }));
        Reg("GAMMA", 1, 1, F1(x =>
        {
            if (x == Math.Floor(x)) return x <= 0 || x > 171 ? NUM : Value.Num(Factorial(x - 1));
            if (x > 171.62437695630271) return NUM;      // beyond it the answer is more than the largest number
            // Below -170.5 it is less than Excel's least number, which is taken for 0.
            double g = x < -170.5 ? 0 : PDF.dgamma(x);
            return g != 0 ? Worked(g) : x < -170.5 ? Value.Num(0) : NotCalculatedHere;
        }));

        // ---- lognormal ----
        Reg("LOGNORM.DIST", 4, 4, Each(v =>
        {
            if (!Three(v, out double x, out double mean, out double sd, out var e) || !Flag(v[3], out bool cumulative, out e)) return e;
            return LogNormalAt(x, mean, sd, cumulative);
        }));
        Reg("LOGNORMDIST", 3, 3, Each(v => Three(v, out double x, out double mean, out double sd, out var e) ? LogNormalAt(x, mean, sd, true) : e));
        Reg("LOGNORM.INV|LOGINV", 3, 3, Each(v =>
        {
            if (!Three(v, out double p, out double mean, out double sd, out var e)) return e;
            return p <= 0 || p >= 1 || sd <= 0 ? NUM : Finite(Math.Exp(mean + sd * PDF.gauinv(p)));
        }));

        // ---- Weibull ----
        Reg("WEIBULL.DIST|WEIBULL", 4, 4, Each(v =>
        {
            if (!Three(v, out double x, out double shape, out double scale, out var e) || !Flag(v[3], out bool cumulative, out e)) return e;
            if (x < 0 || shape <= 0 || scale <= 0) return NUM;
            if (cumulative) return Finite(-Base.expm1(-Math.Pow(x / scale, shape)));
            // At nothing: nothing for a shape above 1. For a shape of 1 or below it is 1 / scale or without limit, and 0 in Excel.
            if (x == 0) return shape > 1 ? Value.Num(0) : NotCalculatedHere;
            double power = Math.Pow(x / scale, shape - 1), whole = power * (x / scale);
            return Finite(shape * power * Math.Exp(-whole) / scale);
        }));

        // ---- counts ----
        Reg("HYPGEOM.DIST", 5, 5, Each(v =>
        {
            if (!Three(v, out double k, out double n, out double successes, out var e) || !ToNum(v[3], out double population, out e) || !Flag(v[4], out bool cumulative, out e)) return e;
            return Hypergeometric(k, n, successes, population, cumulative);
        }));
        Reg("HYPGEOMDIST", 4, 4, Each(v =>
        {
            if (!Three(v, out double k, out double n, out double successes, out var e) || !ToNum(v[3], out double population, out e)) return e;
            return Hypergeometric(k, n, successes, population, false);
        }));
        Reg("NEGBINOM.DIST", 4, 4, Each(v =>
        {
            if (!Three(v, out double failures, out double successes, out double p, out var e) || !Flag(v[3], out bool cumulative, out e)) return e;
            return NegativeBinomial(failures, successes, p, cumulative);
        }));
        Reg("NEGBINOMDIST", 3, 3, Each(v => Three(v, out double failures, out double successes, out double p, out var e) ? NegativeBinomial(failures, successes, p, false) : e));
        Reg("BINOM.INV|CRITBINOM", 3, 3, Each(v =>
        {
            if (!Three(v, out double trials, out double p, out double alpha, out var e)) return e;
            if (trials < 0 || p < 0 || p > 1 || alpha < 0 || alpha > 1) return NUM;
            if (p == 0 || p == 1 || alpha == 0 || alpha == 1) return NUM;       // though CRITBINOM's description allows them
            double n = Math.Floor(trials);
            if (n > MostCounted) return NotCalculatedHere;
            // A chance that equals alpha to the last figures has reached it: in each of 967 such cases Excel answers with that
            // count, as R does. Only where that count is 0 does Excel mostly say 1. A chance that falls short of alpha by a
            // few more steps of rounding may have reached it in truth: not calculated.
            double step = 2.220446049250313e-16 * alpha, near = 2 * step;
            long low = -1, high = (long)n;      // the chance of a count up to low is below alpha; up to high it has reached alpha
            while (high - low > 1)
            {
                long middle = low + (high - low) / 2;
                if (BinomialUpTo(n, p, middle) >= alpha - near) high = middle; else low = middle;
            }
            if (high == 0 && n > 0 && BinomialUpTo(n, p, 0) <= alpha + near) return NotCalculatedHere;
            return low >= 0 && BinomialUpTo(n, p, low) >= alpha - 8 * step ? NotCalculatedHere : Value.Num(high);
        }));
        Reg("BINOM.DIST.RANGE", 3, 4, EachOf((v, call) =>
        {
            if (!Three(v, out double trials, out double p, out double from, out var e)) return e;
            if (!Later(v, call, 3, from, out double to, out e)) return e;
            if (trials < 0 || p < 0 || p > 1 || from < 0) return NUM;
            double n = Math.Floor(trials), s = Math.Floor(from), s2 = Math.Floor(to);
            if (s > n || s2 < s || s2 > n) return NUM;
            return n > MostCounted ? NotCalculatedHere : Finite(BinomialBetween((long)n, p, (long)s, (long)s2));
        }));

        // ---- the normal curve's kin, the gamma function's ----
        Reg("PHI", 1, 1, F1(x => Value.Num(NormalDensity(x))));
        Reg("GAUSS", 1, 1, F1(z => Value.Num(0.5 * PDF.derf(z * Math.Sqrt(0.5)))));
        Reg("ERF", 1, 2, Each(v =>
        {
            if (!ToolPakNum(v[0], out double from, out var e)) return e;
            if (v.Length < 2) return Worked(PDF.derf(from));
            return ToolPakNum(v[1], out double to, out e) ? Worked(ErrorFunctionBetween(from, to)) : e;
        }));
        Reg("ERF.PRECISE", 1, 1, F1(x => Worked(PDF.derf(x)), toolPak: true));
        Reg("ERFC|ERFC.PRECISE", 1, 1, F1(x => Worked(PDF.derfc(x)), toolPak: true));
    }
}
