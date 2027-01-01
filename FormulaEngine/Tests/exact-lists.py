#!/usr/bin/env python3
# Exact answers for lists of numbers that cancel out or lie far apart in size: exact-lists.txt, which ExactListTests.cs holds the engine to.
#
# Every number is taken as the very double the computer holds. Means, spreads, products and least-squares lines are worked out in whole
# fractions, where nothing is rounded, and the chances of the t, F, chi-square and z tests from those fractions to 50 figures.
#
#   python3 exact-lists.py > exact-lists.txt         (a few seconds; the same table every time)
#
# A line of the table: "pair", x, y, a point, a spread, and the answers in the order of the formulas named in the line "formulas"; or "fit", y, the
# variables, whether there is a constant, a point for each variable, and answers with their place in what LINEST gives. "none": there is no answer.
import math, random
from fractions import Fraction as Q
from decimal import Decimal as D, getcontext, localcontext
getcontext().prec = 60; getcontext().Emax = 9999999; getcontext().Emin = -9999999
PI = D('3.14159265358979323846264338327950288419716939937510582097494459230781640628620899862803')
def dec(q): return D(q.numerator) / D(q.denominator)
def root(q): return dec(q).sqrt()

def _bernoulli(n):
    a = [Q(0)] * (n + 1); out = []
    for m in range(n + 1):
        a[m] = Q(1, m + 1)
        for j in range(m, 0, -1): a[j - 1] = j * (a[j - 1] - a[j])
        out.append(a[0])
    return out
_B = _bernoulli(60)
def lgamma(z):
    z = D(z); less = D(1)
    while z < 60: less *= z; z += 1
    s = (z - D('0.5')) * z.ln() - z + (2 * PI).ln() / 2
    for k in range(1, 30): s += dec(_B[2 * k]) / (2 * k * (2 * k - 1)) / z ** (2 * k - 1)
    return s - less.ln()

def ibeta(a, b, x, y):
    """The regularised incomplete beta function at x, with y = 1 - x given for itself."""
    a, b, x, y = D(a), D(b), D(x), D(y)
    if x <= 0: return D(0)
    if y <= 0: return D(1)
    if x > (a + 1) / (a + b + 2): return 1 - ibeta(b, a, y, x)
    term = s = D(1); n = 0
    while term > s * D('1e-56'):
        term *= (a + b + n) / (a + 1 + n) * x; s += term; n += 1
        assert n < 200000
    return (a * x.ln() + b * y.ln() - lgamma(a) - lgamma(b) + lgamma(a + b)).exp() / a * s

def t_two(t2, df):
    """Both tails of Student's t, from the square of t."""
    t2, df = D(t2), D(df)
    return ibeta(df / 2, D('0.5'), df / (df + t2), t2 / (df + t2))
def f_two(f, d1, d2):
    f = D(f); below = ibeta(D(d1) / 2, D(d2) / 2, d1 * f / (d1 * f + d2), d2 / (d1 * f + d2)); above = ibeta(D(d2) / 2, D(d1) / 2, d2 / (d1 * f + d2), d1 * f / (d1 * f + d2))
    return 2 * min(below, above)
def normal_above(z):
    z = D(z)
    if z < 0: return 1 - normal_above(-z)
    if z > 1000: return D(0)
    if z < 5:
        with localcontext() as c:
            c.prec = 90
            term = s = z; k = 0
            while abs(term) > D('1e-80') and k < 2000: k += 1; term *= -z * z / 2 / k; s += term / (2 * k + 1)
            return D('0.5') - s / (2 * PI).sqrt()
    f = z
    for k in range(600, 0, -1): f = z + k / f
    return (-z * z / 2).exp() / (2 * PI).sqrt() / f

def of_pair(x, y, at, sigma):
    """Name of the formula -> the answer: a Decimal, or 'error' where there is none. x and y are lists of floats of one length."""
    X = [Q(v) for v in x]; Y = [Q(v) for v in y]; n = len(X); a0 = Q(at); sg = Q(sigma); out = {}
    mx = sum(X) / n; my = sum(Y) / n; dx = [v - mx for v in X]; dy = [v - my for v in Y]
    sxx = sum(d * d for d in dx); syy = sum(d * d for d in dy); sxy = sum(a * b for a, b in zip(dx, dy))
    bad = 'error'
    out['AVERAGE(x)'] = dec(mx)
    out['VAR.S(x)'] = dec(sxx / (n - 1)) if n > 1 else bad
    out['STDEV.S(x)'] = root(sxx / (n - 1)) if n > 1 else bad
    out['STDEV.P(x)'] = root(sxx / n)
    out['DEVSQ(x)'] = dec(sxx)
    out['AVEDEV(x)'] = dec(sum(abs(d) for d in dx) / n)
    cubes = sum(d ** 3 for d in dx); fourths = sum(d ** 4 for d in dx)
    sign = lambda q: (q > 0) - (q < 0)
    out['SKEW(x)'] = sign(cubes) * root(cubes ** 2 * (n - 1) ** 3 / sxx ** 3) * n / ((n - 1) * (n - 2)) if n > 2 and sxx else bad
    out['SKEW.P(x)'] = sign(cubes) * root(cubes ** 2 * n / sxx ** 3) if n > 2 and sxx else bad
    out['KURT(x)'] = dec(fourths * (n - 1) * n * (n + 1) / sxx ** 2 / ((n - 2) * (n - 3)) - Q(3 * (n - 1) ** 2, (n - 2) * (n - 3))) if n > 3 and sxx else bad
    out['COVARIANCE.P(x,y)'] = dec(sxy / n); out['COVARIANCE.S(x,y)'] = dec(sxy / (n - 1)) if n > 1 else bad
    both = sxx and syy
    out['CORREL(x,y)'] = sign(sxy) * root(sxy ** 2 / (sxx * syy)) if both else bad
    out['RSQ(y,x)'] = dec(sxy ** 2 / (sxx * syy)) if both else bad
    b = sxy / sxx if sxx else None
    out['SLOPE(y,x)'] = dec(b) if sxx else bad
    out['INTERCEPT(y,x)'] = dec(my - b * mx) if sxx else bad
    out['FORECAST.LINEAR(at,y,x)'] = dec(my + b * (a0 - mx)) if sxx else bad
    left = syy - sxy ** 2 / sxx if sxx else None
    out['STEYX(y,x)'] = root(left / (n - 2)) if n > 2 and sxx else bad
    out['INDEX(LINEST(y,x),1)'] = dec(b) if sxx else D(0)
    out['INDEX(LINEST(y,x),2)'] = dec(my - b * mx) if sxx else dec(my)
    out['INDEX(LINEST(y,x,FALSE),1)'] = dec(sum(p * q for p, q in zip(X, Y)) / sum(p * p for p in X)) if any(X) else D(0)
    out['TREND(y,x,at)'] = dec(my + b * (a0 - mx)) if sxx else dec(my)
    d = [p - q for p, q in zip(X, Y)]; md = sum(d) / n; sdd = sum((v - md) ** 2 for v in d)
    out['T.TEST(x,y,2,1)'] = t_two(dec(md ** 2 * n * (n - 1) / sdd), n - 1) if n > 1 and sdd else bad
    diff = (mx - my) ** 2
    if n > 1 and (sxx or syy):
        out['T.TEST(x,y,2,2)'] = t_two(dec(diff / ((sxx + syy) / (2 * n - 2) * Q(2, n))), 2 * n - 2)
        v1 = sxx / (n - 1) / n; v2 = syy / (n - 1) / n
        out['T.TEST(x,y,2,3)'] = t_two(dec(diff / (v1 + v2)), dec((v1 + v2) ** 2 / (v1 ** 2 / (n - 1) + v2 ** 2 / (n - 1))))
    else: out['T.TEST(x,y,2,2)'] = out['T.TEST(x,y,2,3)'] = bad
    out['F.TEST(x,y)'] = f_two(dec(sxx / syy), n - 1, n - 1) if n > 1 and both else bad
    out['Z.TEST(x,at)'] = normal_above(sign(mx - a0) * root((mx - a0) ** 2 * n * (n - 1) / sxx)) if n > 1 and sxx else bad
    out['Z.TEST(x,at,sigma)'] = normal_above(sign(mx - a0) * root((mx - a0) ** 2 * n / sg ** 2)) if n > 1 else bad
    return out

def gamma_above(s, x):
    """The regularised upper incomplete gamma function: the chi-square test."""
    s, x = D(s), D(x)
    if x == 0: return D(1)
    if x < s + 1:
        term = t = 1 / s; n = 0
        while term > t * D('1e-56'): n += 1; term *= x / (s + n); t += term
        return 1 - (s * x.ln() - x - lgamma(s)).exp() * t
    if x > 5000: return D(0)
    f = D(0)
    for k in range(1500, 0, -1): f = k * (k - s) / (x + 2 * k + 1 - s - f)
    return (s * x.ln() - x - lgamma(s)).exp() / (x + 1 - s - f)
def at_place(s, h): k = math.floor(h); return s[k] if k + 1 >= len(s) else s[k] + (h - k) * (s[k + 1] - s[k])
def place(p, steps):
    """The share of the steps: of the decimal that it is written as, a tenth and not the double next to it; of a third as the doubles multiply."""
    return Q(repr(p)) * steps if len(repr(p).replace('.', '').lstrip('0')) <= 15 else Q(p * steps)
def of_place(x, y, p):
    X = [Q(v) for v in x]; Y = [Q(v) for v in y]; n = len(X); s = sorted(X); o = {}
    o['MEDIAN(x)'] = dec(at_place(s, Q(n - 1, 2))); o['PERCENTILE.INC(x,p)'] = dec(at_place(s, place(p, n - 1)))
    h = place(p, n + 1); o['PERCENTILE.EXC(x,p)'] = dec(at_place(s, h - 1)) if 1 <= h <= n else 'error'
    o['QUARTILE.INC(x,1)'] = dec(at_place(s, Q(n - 1, 4))); g = n // 5
    o['SUMSQ(x)'] = dec(sum(v * v for v in X)); o['SUMXMY2(x,y)'] = dec(sum((a - b) ** 2 for a, b in zip(X, Y))); o['SUMX2PY2(x,y)'] = dec(sum(a * a + b * b for a, b in zip(X, Y)))
    o['HARMEAN(ABS(x))'] = dec(n / sum(1 / abs(v) for v in X)) if all(X) else 'error'
    o['GEOMEAN(ABS(x))'] = (sum(dec(abs(v)).ln() for v in X) / n).exp() if all(X) else 'error'
    m = sum(X) / n; sxx = sum((v - m) ** 2 for v in X)
    o['VARPA(x)'] = dec(sxx / n); o['STDEVA(x)'] = root(sxx / (n - 1)); o['SUBTOTAL(7,x)'] = root(sxx / (n - 1)); o['AGGREGATE(11,6,x)'] = dec(sxx / n)
    o['STDEV.S(x,y)'] = root(sum((v - sum(X + Y) / (2 * n)) ** 2 for v in X + Y) / (2 * n - 1))
    o['CHISQ.TEST(x,ABS(y))'] = gamma_above(D(n - 1) / 2, dec(sum((a - abs(b)) ** 2 / abs(b) for a, b in zip(X, Y))) / 2) if all(Y) else 'error'
    return o

def inverse(m):
    n = len(m); a = [row[:] + [Q(int(i == j)) for j in range(n)] for i, row in enumerate(m)]
    for p in range(n):
        r = next((r for r in range(p, n) if a[r][p] != 0), None)
        if r is None: return None
        a[p], a[r] = a[r], a[p]; q = a[p][p]; a[p] = [v / q for v in a[p]]
        for r in range(n):
            if r != p and a[r][p] != 0: f = a[r][p]; a[r] = [u - f * v for u, v in zip(a[r], a[p])]
    return [row[n:] for row in a]
def fit(xs, y, constant, at):
    n = len(y); k = len(xs); cols = [[Q(v) for v in c] for c in xs] + ([[Q(1)] * n] if constant else []); Y = [Q(v) for v in y]; s = len(cols)
    if n < s: return None
    inv = inverse([[sum(p * q for p, q in zip(a, b)) for b in cols] for a in cols])
    if inv is None: return None
    rhs = [sum(p * q for p, q in zip(a, Y)) for a in cols]; b = [sum(inv[i][j] * rhs[j] for j in range(s)) for i in range(s)]
    left = sum((Y[i] - sum(b[j] * cols[j][i] for j in range(s))) ** 2 for i in range(n)); my = sum(Y) / n if constant else 0
    total = sum((v - my) ** 2 for v in Y); df = n - s; out = {}
    for j in range(k): out[f'1,{k - j}'] = dec(b[j])
    out[f'1,{k + 1}'] = dec(b[k]) if constant else D(0)
    out['trend'] = dec(sum(b[j] * Q(at[j]) for j in range(k)) + (b[k] if constant else 0))
    if df > 0 and left:
        for j in range(k): out[f'2,{k - j}'] = root(left / df * inv[j][j])
        if constant: out[f'2,{k + 1}'] = root(left / df * inv[k][k])
        out['3,1'] = dec(1 - left / total); out['3,2'] = root(left / df); out['4,1'] = dec((total - left) / k / (left / df)); out['5,1'] = dec(total - left); out['5,2'] = dec(left)
    return out

R = random.Random(29122026)
def plain(n): return [float(R.randint(-9, 9)) for _ in range(n)]
def tenths(n): return [R.randint(-99, 99) / 10 for _ in range(n)]
EXP = [0, 0, 1, 5, 14, 16, 20, 32, -5, -16, -20, -40, 100, -100, 160, -170, 200, -200, 300, -300, -310]
def mixed(n):
    e = [R.choice(EXP) for _ in range(R.randint(1, 3))]; v = []
    while len(v) < n:
        a = float('%de%d' % (R.choice([1, 1, 2, 3, 7]) * R.choice([-1, 1]), R.choice(e))); v.append(a)
        if len(v) < n and R.random() < .5: v.append(-a)
    R.shuffle(v); return v
def close(n):
    c = R.choice([1e15, 1e12, 9007199254740980., 0.1, 1 / 3, 1e300, 1e-300, -1e16]); u = math.ulp(c)
    return [c + R.randint(-4, 4) * u * R.choice([1, 1, 8]) for _ in range(n)]
def scaled(n):
    p = R.choice([300, -300, 150, -150, 99, 101, -99, -101, 500, -500, 1000, -1040]); return [math.ldexp(v, p) for v in plain(n)]
def one_large(n): v = plain(n); v[R.randrange(n)] = R.choice([1e14, 1e20, 1e100, 1e200, 1e300]); return v
LISTS = [plain, tenths, mixed, mixed, close, scaled, one_large]
def pair():
    n = R.choice([2, 3, 3, 4, 4, 5, 6, 8]); x = R.choice(LISTS)(n); k = R.random()
    if k < .45: y = R.choice(LISTS)(n)
    elif k < .75:       # on a line or next to one
        a, b = R.choice([(0, 1), (1, 2), (-3, 0.5), (32, 1.8), (0.1, 0.1), (1e16, 1), (0, -1e-20), (5, 0)]); y = [a + b * v for v in x]
        if R.random() < .6: i = R.randrange(n); y[i] = R.choice([y[i] + 1, y[i] - 1, math.nextafter(y[i], math.inf), y[i] + 1e-3, 0.0])
    elif k < .9: y = [v * v if abs(v) < 1e150 else abs(v) for v in x]   # nothing to do with x where x lies evenly round 0
    else: y = [v + R.choice([0, 1, 0, 2]) for v in x]
    if not all(math.isfinite(v) for v in x + y): return pair()
    return x, y
def column(n):
    k = R.random()
    if k < .35: return [float(R.randint(-9, 9)) for _ in range(n)]
    if k < .6: return [R.randint(-99, 99) / 10 for _ in range(n)]
    if k < .7: return [float('%de%d' % (R.randint(-9, 9), R.choice([0, 3, 8, 14, -6]))) for _ in range(n)]
    if k < .8: return [math.ldexp(R.randint(-9, 9), R.choice([90, -90, 40, -40])) for _ in range(n)]
    if k < .9: return [45000.0 + R.randint(0, 400) for _ in range(n)]
    return [R.gauss(0, 1) for _ in range(n)]
def case():
    k = R.choice([1, 1, 2, 2, 3, 4]); constant = R.random() < .75; n = k + 1 + R.choice([0, 1, 2, 3, 5, 9]); h = R.random()
    if h < .25: x = column(n); xs = [[v ** (j + 1) for v in x] for j in range(k)]
    elif h < .4 and k > 1: xs = [column(n) for _ in range(k)]; xs[-1] = [a + R.choice([0, 1, -1]) * 10.0 ** R.choice([-2, -4, -6]) for a in xs[0]]
    else: xs = [column(n) for _ in range(k)]
    g = R.random()
    if g < .4: y = column(n)
    elif g < .8:
        b = [R.choice([0, 1, -2, 0.5, 0.1, 1.8]) for _ in range(k)]; c = R.choice([0, 0, 32, 1, 1e6]); y = [c + sum(p * q[i] for p, q in zip(b, xs)) for i in range(n)]
        if R.random() < .7: i = R.randrange(n); y[i] += R.choice([1, -1, 1e-3, 1e3, 1e-7])
    else: y = [xs[0][i] ** 2 for i in range(n)]
    if not all(math.isfinite(v) and (v == 0 or 1e-90 < abs(v) < 1e90) for c in xs + [y] for v in c): return case()
    return xs, y, constant, [R.choice([0.0, 1.0, c[0], sum(c) / n, 1e10]) for c in xs]

def shown(v): return 'none' if isinstance(v, str) else '0' if v == 0 else format(v, '.16e')
def numbers(l): return ' '.join(repr(v) for v in l)
named = False
for _ in range(300):
    x, y = pair()
    at = R.choice([0.0, 1.0, x[0], y[0], 1e20, 0.5]); sigma = R.choice([1.0, 1e-40, 2.5, 1e20, 1e-300, 1e200, abs(x[0]) or 1.0]); p = R.choice([0.1, 0.25, 0.5, 0.9, 0.99, 1 / 3])
    found = {**of_pair(x, y, at, sigma), **of_place(x, y, p)}
    if not named: print('formulas', *found, sep='\t'); named = True
    print('pair', numbers(x), numbers(y), repr(at), repr(sigma), repr(p), *map(shown, found.values()), sep='\t')
fits = 0
while fits < 200:
    xs, y, constant, at = case(); found = fit(xs, y, constant, at)
    if found is None: continue
    fits += 1
    print('fit', numbers(y), ';'.join(map(numbers, xs)), constant, numbers(at), *(f'{place} {shown(v)}' for place, v in found.items()), sep='\t')
