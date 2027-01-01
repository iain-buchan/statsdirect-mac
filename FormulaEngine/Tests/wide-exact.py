#!/usr/bin/env python3
"""The arithmetic of StatsDirect.Formulas/Wide.cs, written out again in Python and held to exact fractions.

    python3 FormulaEngine/Tests/wide-exact.py

Wide carries a number as two doubles. This script repeats its sum, product, quotient and root step for step and
compares each with the exact answer in rational arithmetic, for 20,000 pairs of numbers drawn at random (the same
pairs every time). It prints the largest error of each, as a share of the answer: all four are below 1 part in 10^31.
The C# itself is held to answers known exactly by the tests of the matrices (Tests/FunctionTests.cs); this script
shows that the method is sound, apart from how it is written there. The fused step of the product is worked out
exactly here, as the processor works it out.
"""
import math
import random
from fractions import Fraction


def fast(a, b):
    s = a + b
    return (s, b - (s - a))


def two(a, b):
    s = a + b
    v = s - a
    return (s, (a - (s - v)) + (b - v))


def product(a, b):
    p = a * b
    return (p, float(Fraction(a) * Fraction(b) - Fraction(p)))


def add(a, b):
    s, t = two(a[0], b[0]), two(a[1], b[1])
    v = fast(s[0], s[1] + t[0])
    return fast(v[0], v[1] + t[1])


def sub(a, b):
    return add(a, (-b[0], -b[1]))


def mul(a, b):
    p = product(a[0], b[0])
    return fast(p[0], p[1] + (a[0] * b[1] + a[1] * b[0]))


def div(a, b):
    first = a[0] / b[0]
    rest = sub(a, mul(b, (first, 0.0)))
    second = rest[0] / b[0]
    rest = sub(rest, mul(b, (second, 0.0)))
    third = rest[0] / b[0]
    return add(fast(first, second), (third, 0.0))


def root(a):
    x = 1 / math.sqrt(a[0])
    r = a[0] * x
    rest = sub(a, product(r, r))
    return two(r, rest[0] * (x * 0.5))


def exact(a):
    return Fraction(a[0]) + Fraction(a[1])


def drawn():
    hi = random.uniform(-1, 1) * 10 ** random.randint(-8, 8)
    return fast(hi, hi * random.uniform(-1, 1) * 2 ** -53)


random.seed(7)
worst = {"sum": 0.0, "product": 0.0, "quotient": 0.0, "root": 0.0}
for _ in range(20000):
    a, b = drawn(), drawn()
    for name, got, true in (("sum", add(a, b), exact(a) + exact(b)), ("product", mul(a, b), exact(a) * exact(b)), ("quotient", div(a, b), exact(a) / exact(b))):
        if true != 0:
            worst[name] = max(worst[name], abs(float((exact(got) - true) / true)))
    c = (abs(a[0]), a[1] if a[0] > 0 else -a[1])
    r = exact(root(c))
    worst["root"] = max(worst["root"], abs(float((r * r - exact(c)) / exact(c))) / 2)
for name, error in worst.items():
    print("%-9s %.1e" % (name, error))
if max(worst.values()) > 1e-31:
    raise SystemExit("an error above 1 part in 10^31")
print("all below 1 part in 10^31")
