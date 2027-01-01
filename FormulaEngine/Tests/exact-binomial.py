#!/usr/bin/env python3
# Exact chances of runs of binomial counts: the reference values named binom_below, binom_above, binom_below_near,
# binom_above_near and binom_across_near in reference.R.
#
# Each run is added up in decimal arithmetic of 70 figures, from the very number the computer holds for p (0.37 is not
# that number: the nearest it can hold is 0.36999999999999999555910790149937...). Beside each exact value this prints
# how far R's two ways of getting it are out: the sum of dbinom over the run, and the difference of two pbinom tails.
#
#   python3 exact-binomial.py            (about five minutes; R is asked for its values if Rscript is at hand)
import math, shutil, subprocess
from decimal import Decimal, getcontext

getcontext().prec = 70
getcontext().Emax = 10**12
getcontext().Emin = -10**12

def run(n, p, first, last):
    pd = Decimal(p); qd = 1 - pd
    term = Decimal(math.comb(n, first)) * pd ** first * qd ** (n - first)
    total = Decimal(0); ratio = pd / qd
    for k in range(first, last + 1):
        total += term
        term = term * (n - k) / (k + 1) * ratio
    return total

n, p = 2000000, 0.37
cases = [("binom_below", 700000, 735000), ("binom_above", 742000, 760000), ("binom_above_near", 741000, 742500),
         ("binom_below_near", 737000, 739000), ("binom_across_near", 739500, 740800)]
rscript = shutil.which("Rscript") or "/usr/local/bin/Rscript"
script = "n <- 2e6; p <- 0.37\n"
for name, a, b in cases:
    script += (f"cat(format(sum(dbinom({a}:{b}, n, p)), digits=17), format(pbinom({b}, n, p) - pbinom({a}-1, n, p), digits=17), "
               f"format(pbinom({a}-1, n, p, lower.tail=FALSE) - pbinom({b}, n, p, lower.tail=FALSE), digits=17), '\\n')\n")
try:
    lines = subprocess.run([rscript, "-e", script], capture_output=True, text=True).stdout.strip().splitlines()
except OSError:
    lines = []
for i, (name, a, b) in enumerate(cases):
    exact = run(n, p, a, b)
    text = f"{name:18s} counts {a} to {b}: {exact:.17e}"
    if i < len(lines) and len(lines[i].split()) == 3:
        s, lower, upper = [Decimal(x) for x in lines[i].split()]
        off = lambda v: "%.1e" % abs((v - exact) / exact)
        text += f"   R: sum of dbinom out by {off(s)}, lower tails by {off(lower)}, upper tails by {off(upper)}"
    print(text)
