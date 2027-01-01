#!/usr/bin/env python3
"""Breaks the engine on purpose, at places drawn by lot, and says which of the faults the tests notice.

    FORMULA_DOTNET=/path/to/dotnet FORMULA_HOME=/path/to/a/folder NumericsDir=/path/to/Numerics \\
        python3 faults.py REPORT [--count N] [--seed S] [--part I/K] [--files NAME,NAME] [--list]
    FORMULA_NODE=/path/to/node python3 faults.py REPORT --page FOLDER [--count N] [--seed S] [--part I/K] [--list]

Nobody chooses the faults: every place in the source where one small change makes a fault is found (a comparison that
lets its edge through or keeps it out, plus for minus, times for divided by, and for or, true for false, one error value
for another, the larger for the smaller, rounding down for rounding up, a whole number one larger), and N of them are
drawn, the same ones for the same seed and the same source. So the share that the tests notice is a fair measure of
the tests, and each one they miss is looked at afterwards: the change makes no difference that can be seen, or a test
was missing.

RUN IT ON A COPY OF THE FOLDER: each fault is written into the source, the engine built, the tests run up to the first
that fails, and the file put back. --part I/K takes every K-th of the drawn faults, so that K copies can share the work.
--page FOLDER breaks the page's side in that folder (a copy of Grid) instead of the engine.

A fault counts as noticed when a test fails, or when the tests stop on an accident or do not come back within four
minutes. One that does not build is no fault of the kind meant, and is left out of the count.
"""
import os
import random
import re
import subprocess
import sys

args = sys.argv[1:]


def option(flag, default):
    if flag not in args:
        return default
    at = args.index(flag)
    value = args[at + 1]
    del args[at:at + 2]
    return value


PAGE = option("--page", None)
COUNT, SEED = int(option("--count", "60" if PAGE else "400")), int(option("--seed", "29122026"))
PART, PARTS = (int(x) for x in option("--part", "1/1").split("/"))
ONLY = option("--files", None)
LIST = "--list" in args
if LIST:
    args.remove("--list")
OUT = args[0] if args else None

T = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FOLDER = PAGE or os.path.join(T, "StatsDirect.Formulas")
NAMES = ONLY.split(",") if ONLY else ["engine-calculation.mjs", "formula-entry.mjs", "formula-session.mjs"] if PAGE else sorted(
    name for name in os.listdir(FOLDER) if name.endswith(".cs"))

# One small change each: (what to find in the code of a line, what to put there, what it is called).
CHANGES = [
    (r" <= ", " < ", "<= made <"), (r" < ", " <= ", "< made <="), (r" >= ", " > ", ">= made >"), (r" > ", " >= ", "> made >="),
    (r" ==(=?) ", r" !=\1 ", "== made !="), (r" !=(=?) ", r" ==\1 ", "!= made =="),
    (r" \+ ", " - ", "plus made minus"), (r" - ", " + ", "minus made plus"), (r" \* ", " / ", "times made divided by"), (r" / ", " * ", "divided by made times"),
    (r" && ", " || ", "and made or"), (r" \|\| ", " && ", "or made and"),
    (r"\btrue\b", "false", "true made false"), (r"\bfalse\b", "true", "false made true"),
    (r"\breturn NUM;", "return VALUE;", "#NUM! made #VALUE!"), (r"\breturn VALUE;", "return NUM;", "#VALUE! made #NUM!"),
    (r"\breturn DIV0;", "return NUM;", "#DIV/0! made #NUM!"), (r"\breturn NA;", "return VALUE;", "#N/A made #VALUE!"),
    (r"\bMath\.[Ff]loor\b", "Math.Ceiling", "rounding down made rounding up"), (r"\bMath\.[Cc]eil(?:ing)?\b", "Math.Floor", "rounding up made rounding down"),
    (r"\bMath\.[Mm]in\b", "Math.Max", "the smaller made the larger"), (r"\bMath\.[Mm]ax\b", "Math.Min", "the larger made the smaller"),
    (r"(?<![\w.])\d{1,2}(?![\w.])", None, "a whole number one larger"),
]


def code_of(line):
    """The line with what stands in quotes and after // blanked out, each character in its place."""
    out, i, n = [], 0, len(line)
    while i < n:
        c = line[i]
        if line[i:i + 2] == "//":
            out.append(" " * (n - i))
            break
        if c in "\"`" or (c == "'" and i + 2 < n):
            j = i + 1
            while j < n and line[j] != c:
                j += 2 if line[j] == "\\" else 1
            j = min(j, n - 1)
            out.append(" " * (j - i + 1))
            i = j + 1
            continue
        out.append(c)
        i += 1
    return "".join(out)


def places():
    """Every (file, line number, start, end, replacement, kind) where one change makes a fault."""
    for name in NAMES:
        raw = False
        for number, line in enumerate(TEXTS[name].split("\n"), 1):
            stripped = line.strip()
            if line.count('"""') % 2 == 1:
                raw = not raw
                continue
            if raw or not stripped or stripped.startswith(("//", "using ", "import ", "namespace ", "[", "*", "/*")) or "const string" in line or '"""' in line or '@"' in line:
                continue
            code = code_of(line)
            for pattern, new, kind in CHANGES:
                for m in re.finditer(pattern, code):
                    if new is None:
                        # Not the numbers of arguments a function takes, not a table of numbers, not the exponent of a number.
                        if "Reg(" in code or code.count(",") > 8 or "static readonly" in code or re.search(r"[eE][-+]?$", code[:m.start()]):
                            continue
                        replacement = str(int(m.group(0)) + 1)
                    else:
                        replacement = m.expand(new)
                        if PAGE:
                            replacement = replacement.replace("Ceiling", "ceil").replace("Math.F", "Math.f").replace("Math.M", "Math.m")
                    yield name, number, m.start(), m.end(), replacement, kind


def drawn():
    rng = random.Random(SEED)
    # Whole numbers stand everywhere: one in four of their places takes part in the draw. No two faults on one line.
    everything = [place for place in places() if place[5] != "a whole number one larger" or rng.random() < 0.25]
    rng.shuffle(everything)
    chosen = {}
    for place in everything:
        if len(chosen) < COUNT:
            chosen.setdefault(place[:2], place)
    return sorted(chosen.values()), len(everything)


def label(place):
    name, number, start, end, replacement, kind = place
    return f"{name} line {number}: {kind}: {TEXTS[name].split(chr(10))[number - 1].strip()[:170]}"


env = dict(os.environ)
env.setdefault("MSBUILDDISABLENODEREUSE", "1")
env.setdefault("DOTNET_CLI_USE_MSBUILD_SERVER", "0")
env.setdefault("DOTNET_GCHeapHardLimit", "0x200000000")     # a fault that asks for memory without end is stopped by the runtime
env["FORMULA_TEST_STOP"] = "1"                              # up to the first test that fails, the long ones last


def try_it():
    """What the tests say of the source as it stands: (NO BUILD, NOTICED or MISSED, a line about it)."""
    if PAGE:
        ran = subprocess.run([env.get("FORMULA_NODE", "node"), "--test"], cwd=FOLDER, env=env, capture_output=True, text=True, timeout=240)
        failed = re.findall(r"^✖ (.*?) \(", ran.stdout, re.M)
        return ("NOTICED ", failed[0][:170]) if failed or ran.returncode else ("MISSED  ", "every test passed")
    built = subprocess.run(["nice", "-n", "5", os.path.join(T, "build.sh"), "Tests"], env=env, capture_output=True, text=True)
    if built.returncode != 0:
        return "NO BUILD", next((line.split("error ")[1][:150] for line in built.stdout.splitlines() if " error " in line), "")
    program = os.path.join(T, "Tests", "bin", "Release", "net10.0", "StatsDirect.Formulas.Tests.dll")
    try:
        ran = subprocess.run(["nice", "-n", "5", env.get("FORMULA_DOTNET", "dotnet"), program], env=env, capture_output=True, text=True, timeout=240)
    except subprocess.TimeoutExpired:
        return "NOTICED ", "the tests did not come back in four minutes"
    failed = [line for line in ran.stdout.splitlines() if line.startswith("FAIL")]
    if failed or ran.returncode:
        return "NOTICED ", failed[0][:170] if failed else (ran.stderr.strip().splitlines() or ["the tests stopped"])[-1][:170]
    return "MISSED  ", ran.stdout.strip().splitlines()[-1]


TEXTS = {name: open(os.path.join(FOLDER, name), encoding="utf-8").read() for name in NAMES}
chosen, total = drawn()
mine = chosen[PART - 1::PARTS]
if LIST:
    print("\n".join(label(place) for place in mine) + f"\n\n{len(chosen)} drawn of {total} places in {len(NAMES)} files; {len(mine)} in this part.")
    raise SystemExit(0)
counts, report = {"NOTICED ": 0, "MISSED  ": 0, "NO BUILD": 0}, []
for place in mine:
    name, number, start, end, replacement, kind = place
    path, lines = os.path.join(FOLDER, name), TEXTS[name].split("\n")
    lines[number - 1] = lines[number - 1][:start] + replacement + lines[number - 1][end:]
    try:
        open(path, "w", encoding="utf-8").write("\n".join(lines))
        verdict, said = try_it()
    finally:
        open(path, "w", encoding="utf-8").write(TEXTS[name])
    counts[verdict] += 1
    report.append(f"{verdict} {label(place)}\n         {said}")
    print(report[-1], flush=True)
closing = f"{counts['NOTICED ']} noticed, {counts['MISSED  ']} missed, {counts['NO BUILD']} that do not build; part {PART} of {PARTS}, seed {SEED}, {len(chosen)} drawn of {total} places."
print("\n" + closing)
if OUT:
    open(OUT, "w", encoding="utf-8").write("\n".join(report) + "\n\n" + closing + "\n")
verdict, said = try_it()        # leave the build as the unbroken source makes it
print("With the faults taken out again: " + said)
