/* Two-group weighting or single-use nearest-neighbour matching.
   Fit the design before accessing outcomes. Keep the numerical state private
   for the joint treatment-score and outcome uncertainty calculation. */
(() => {
    "use strict";
    const fitted = new WeakMap();
    const separate = "The groups separate or the probabilities approach 0 or 1 too closely. Check overlap, sparse levels and model terms.";
    const scaleError = "The calculation exceeded numerical precision. Check units and rescale extreme values.";
    function check(ok, message) {
        if (!ok) throw new Error(message);
    }
    function numeric(values, n, name) {
        check(Array.isArray(values) && values.length === n && Array.from(values).every(Number.isFinite),
            name + " needs one finite number per analysis row.");
    }
    function sum(x) {
        let s = 0, c = 0;
        for (const v of x) {
            const y = v - c, t = s + y;
            c = (t - s) - y;
            s = t;
        }
        return s;
    }
    function dot(a, b) {
        let s = 0;
        for (let j = 0; j < a.length; ++j) s += a[j] * b[j];
        return s;
    }
    function normalise(x, label) {
        const d = x.map(v => v - x[0]);
        const m = sum(d) / d.length;
        for (let i = 0; i < d.length; ++i) d[i] -= m;
        const sd = Math.sqrt(dot(d, d) / d.length);
        check(Number.isFinite(sd), scaleError);
        check(sd > 0, label + " has no usable variation. Check the selected rows and model terms.");
        return d.map(v => v / sd);
    }
    function naturalSpline(x, name, knots) {
        // Restricted cubic basis, boundary knots at the sample extremes.
        // Two internal knots at linearly interpolated sample tertiles.
        const z = x.slice().sort((a, b) => a - b);
        const lo = z[0], span = z[z.length - 1] - lo;
        const cut = [1, 2].map(j => {
            const h = j * (z.length - 1) / 3, i = Math.floor(h);
            return z[i] + (h - i) * (z[i + 1] - z[i]);
        });
        const [u, v] = cut.map(k => (k - lo) / span);
        check(0 < u && u < v && v < 1,
            name + " has tied or boundary spline knots. Choose a simpler term.");
        knots.push({ name, values: cut });
        const t = x.map(w => (w - lo) / span);
        return [0, u].map(k => t.map(w =>
            Math.max(0, w - k) ** 3 - (1 - k) / (1 - v) * Math.max(0, w - v) ** 3));
    }
    function model(a, vars, interaction, warnings) {
        const n = a.length, names = new Set(), knots = [], references = [], checks = [];
        const columns = [Array(n).fill(1)];
        function add(values, label) {
            check(columns.length < 60,
                "Reduce the number of terms or levels. The model can have up to 60 coefficients including the intercept.");
            const col = normalise(values, label);
            columns.push(col);
            return col;
        }
        function monitor(label, values, binary = false) {
            checks.push({ label, values, binary });
        }
        const blocks = vars.map(({ name, values, kind }) => {
            check(typeof name === "string" && name.trim() && !names.has(name),
                "Use a distinct heading for each baseline variable.");
            names.add(name);
            const basis = [], raw = [];
            if (kind === "factor") {
                check(Array.isArray(values) && values.length === n &&
                    Array.from(values).every(x => typeof x === "string" && x.trim()),
                    "Check the categories in " + name + " for blank values.");
                const levels = Array.from(new Set(values)).sort();
                check(levels.length >= 2, name + " has only one category in this sample.");
                check(levels.length <= 25, name + " has more than 25 categories. Check for an identifier or a continuous measure.");
                references.push({ name, level: levels[0] });
                const sparse = [];
                for (const level of levels) {
                    const x = values.map(v => Number(v === level));
                    const label = name + " = " + level;
                    const treated = dot(a, x), control = sum(x) - treated;
                    check(treated && control, label + " occurs in only one group. Check overlap and coding before fitting.");
                    if (Math.min(treated, control) < 5) sparse.push(level);
                    monitor(label, x, true);
                    if (level !== levels[0]) {
                        basis.push(add(x, label));
                        raw.push({ label, values: x, binary: true });
                    }
                }
                if (sparse.length) warnings.push(name + " has fewer than five observations in at least one group for " + sparse.join(", ") + ".");
            } else {
                check(["linear", "quadratic", "spline"].includes(kind), "Choose a model term for " + name + ".");
                numeric(values, n, name);
                const x = values.slice();
                const z = add(x, name);
                basis.push(z);
                raw.push({ label: name, values: x, binary: false });
                monitor(name, x);
                if (name === "Age (training)") monitor("Under 25", x.map(v => Number(v < 25)), true);
                if (kind === "quadratic") {
                    basis.push(add(z.map(v => v * v), name + "²"));
                    monitor(name + "²", x.map(v => v * v));
                }
                if (kind === "spline") {
                    for (const term of naturalSpline(x, name, knots))
                        basis.push(add(term, name + " spline"));
                }
            }
            return { basis, raw };
        });
        if (interaction != null) {
            check(Array.isArray(interaction) && interaction.length === 2 &&
                interaction.every(i => Number.isInteger(i) && i >= 0 && i < blocks.length) &&
                interaction[0] !== interaction[1], "Choose two different baseline variables for the interaction.");
            const [left, right] = interaction.map(i => blocks[i]);
            const label = interaction.map(i => vars[i].name).join(" × ");
            // Include all cross-products of the two term bases. Display the
            // products of the original variables in natural units for balance.
            for (const u of left.basis)
                for (const v of right.basis) add(u.map((x, i) => x * v[i]), label);
            for (const u of left.raw)
                for (const v of right.raw)
                    monitor(u.label + " × " + v.label, u.values.map((x, i) => x * v.values[i]), u.binary && v.binary);
        }
        check(columns.length < n, "Too many model terms for the available complete rows.");
        const rows = a.map((_, i) => Float64Array.from(columns, col => col[i]));
        return { rows, checks, knots, references };
    }

    // Factor the logistic information as L L'. All predictor columns have
    // unit root mean square so pivots are comparable across columns.
    function factor(info, n, iteration) {
        for (let j = 0; j < info.length; ++j) {
            for (let k = 0; k <= j; ++k) {
                let v = info[j][k];
                for (let l = 0; l < k; ++l) v -= info[j][l] * info[k][l];
                if (j === k) {
                    check(v > 1e-12 * n, iteration === 0 ?
                        "The model terms are redundant or almost collinear. Check for duplicate variables or empty combinations." : separate);
                    info[j][j] = Math.sqrt(v);
                } else info[j][k] = v / info[k][k];
            }
        }
        return info;
    }
    function solve(L, rhs) {
        const x = rhs.slice();
        for (let j = 0; j < x.length; ++j) {
            for (let k = 0; k < j; ++k) x[j] -= L[j][k] * x[k];
            x[j] /= L[j][j];
        }
        for (let j = x.length - 1; j >= 0; --j) {
            for (let k = j + 1; k < x.length; ++k) x[j] -= L[k][j] * x[k];
            x[j] /= L[j][j];
        }
        return x;
    }
    function loss(a, eta) {
        let value = 0;
        for (let i = 0; i < a.length; ++i) {
            const z = a[i] ? -eta[i] : eta[i];
            value += Math.max(0, z) + Math.log1p(Math.exp(-Math.abs(z)));
        }
        return value;
    }
    function logistic(a, rows, treated) {
        const n = a.length, p = rows[0].length;
        let eta = Array(n).fill(Math.log(treated / (n - treated)));
        for (let iterations = 0; iterations < 60; ++iterations) {
            const info = Array.from({ length: p }, () => new Float64Array(p));
            const score = new Float64Array(p);
            const ps = eta.map(z => 1 / (1 + Math.exp(-z)));
            for (let i = 0; i < n; ++i) {
                const x = rows[i], e = ps[i], v = e * (1 - e);
                for (let j = 0; j < p; ++j) {
                    score[j] += (a[i] - e) * x[j];
                    const f = v * x[j];
                    for (let k = 0; k <= j; ++k) info[j][k] += f * x[k];
                }
            }
            const L = factor(info, n, iterations);
            const step = solve(L, score);
            const d = rows.map(x => dot(x, step));
            if (d.every(v => Math.abs(v) < 1e-9)) {
                check(ps.every(e => e > 1e-10 && e < 1 - 1e-10), separate);
                return { ps, eta, L, iterations };
            }
            const current = loss(a, eta);
            let fraction = 1;
            while (true) {
                const next = eta.map((z, i) => z + fraction * d[i]);
                if (loss(a, next) <= current + 1e-13 * n) {
                    eta = next;
                    break;
                }
                fraction /= 2;
                check(fraction > 1e-9, separate);
            }
        }
        throw new Error("Logistic regression did not converge. Check for separation and simplify the model.");
    }

    function weight(target, a, e) {
        if (target === "ATT") return a ? 1 : e / (1 - e);
        if (target === "ATE") return a ? 1 / e : 1 / (1 - e);
        return a ? 1 - e : e;
    }
    function logWeightSlope(target, a, e) {
        if (target === "ATT") return a ? 0 : 1;
        if (target === "ATE") return a ? e - 1 : e;
        return a ? -e : 1 - e;
    }
    function byGroup(a, values) {
        const groups = [[], []];
        for (let i = 0; i < a.length; ++i) groups[a[i]].push(values[i]);
        return groups;
    }
    function moments(x, w, sw, binary) {
        const m = sum(x) / x.length;
        const weighted = sum(x.map((v, i) => w[i] * v)) / sw;
        const variance = binary ? m * (1 - m) : sum(x.map(v => (v - m) ** 2)) / (x.length - 1);
        check([m, weighted, variance].every(Number.isFinite), scaleError);
        return { m, weighted, variance };
    }
    function diagnose(row, a, groups, totals, target) {
        // One common origin preserves small contrasts when both means have a large offset.
        const origin = row.binary ? 0 : row.values[0];
        const centered = row.values.map(x => x - origin);
        const [c, t] = byGroup(a, centered).map((x, g) => moments(x, groups[g], totals[g], row.binary));
        // Use a fixed unweighted denominator at both stages, including for
        // indicator differences. Zero variance gives an undefined SMD.
        const sd = Math.sqrt(target === "ATT" ? t.variance : (t.variance + c.variance) / 2);
        const smd = difference => sd > 0 ? difference / sd : null;
        const diff0 = t.m - c.m, diff1 = t.weighted - c.weighted;
        return { ...row, t0: origin + t.m, c0: origin + c.m,
            t1: origin + t.weighted, c1: origin + c.weighted, diff0, diff1,
            smd0: smd(diff0), smd1: smd(diff1) };
    }

    // The two closest available controls bracket each treated person in
    // distance order. Compress paths through controls that have been used.
    function match(a, ps, eta, { order, caliper }) {
        check(order === "largest" || order === "data", "Choose the order for matching treated people.");
        check(caliper == null || (Number.isFinite(caliper) && caliper > 0),
            "Use a positive caliper in standard deviations of the logit, or turn it off.");
        const n = a.length, distance = Array.from(caliper == null ? ps : eta);
        let width = null;
        if (caliper != null) {
            const shifted = eta.map(x => x - eta[0]);
            const mean = sum(shifted) / n;
            const sd = Math.sqrt(sum(shifted.map(x => (x - mean) ** 2)) / (n - 1));
            const scale = eta.reduce((v, x) => Math.max(v, Math.abs(x)), 1);
            width = caliper * sd;
            check(sd > 64 * Number.EPSILON * scale && Number.isFinite(width) && width > 0,
                "The logit caliper has no usable width. Check the model and caliper.");
        }
        const sorted = Array.from(a.keys()).sort((i, j) => distance[i] - distance[j] || i - j);
        // Scores that are equal in theory can differ in their last digits.
        // Give each run of them one value, so that rounding decides no pair.
        const rounding = 64 * Number.EPSILON * distance.reduce((v, x) => Math.max(v, Math.abs(x)), 1);
        for (let k = 1, last = distance[sorted[0]]; k < n; ++k) {
            const i = sorted[k], x = distance[i];
            if (x - last <= rounding) distance[i] = distance[sorted[k - 1]];
            last = x;
        }
        sorted.sort((i, j) => distance[i] - distance[j] || i - j);
        const treated = Array.from(a.keys()).filter(i => a[i]);
        if (order === "largest") treated.sort((i, j) => distance[j] - distance[i] || i - j);
        const left = new Int32Array(n), right = new Int32Array(n), rank = new Int32Array(n);
        for (let k = 0, l = -1, r = -1; k < n; ++k) {
            const i = sorted[k], j = sorted[n - k - 1];
            rank[i] = k;
            left[i] = l;
            right[j] = r;
            if (!a[i]) l = i;
            if (!a[j]) r = j;
        }
        const w = Array(n).fill(0), pairs = [];
        function closest(i, side) {
            let j = side[i];
            while (j !== -1 && w[j]) j = side[j];
            while (side[i] !== j) {
                const k = side[i];
                side[i] = j;
                i = k;
            }
            return j;
        }
        for (const i of treated) {
            const l = closest(i, left), r = closest(i, right);
            const dl = l < 0 ? Infinity : distance[i] - distance[l];
            const dr = r < 0 ? Infinity : distance[r] - distance[i];
            // If scores tie, prefer the closer position in the original
            // sorted sample, including intervening people already paired.
            // Equal rank displacement favours the left neighbour.
            if (l < 0 && r < 0) break;
            const j = dl < dr || (dl === dr && rank[i] - rank[l] <= rank[r] - rank[i]) ? l : r;
            if (width != null && Math.min(dl, dr) > width) continue;
            pairs.push([i, j]);
            w[i] = w[j] = 1;
        }
        check(pairs.length, "No pairs meet this caliper. Review overlap and the study question before changing the design.");
        pairs.sort((p, q) => p[0] - q[0]);
        return { pairs, width, w };
    }

    // Central 95% Student t quantile. With theta = atan(t/sqrt(df)) the
    // central probability is the normalised integral of cos(theta)^(df-1).
    // Integrate by parts from df=1 or 2 to avoid subtracting tail probabilities.
    function pairedCritical(df) {
        function central(t) {
            const angle = Math.atan(t / Math.sqrt(df)), s = Math.sin(angle), c = Math.cos(angle);
            const initial = df % 2 === 0 ? 2 : 1;
            let value = initial === 2 ? s : 2 * angle / Math.PI;
            let term = initial === 2 ? s * c * c / 2 : 2 * s * c / Math.PI;
            let compensation = 0;
            for (let j = initial; j < df; j += 2) {
                const increment = term - compensation, next = value + increment;
                compensation = (next - value) - increment;
                value = next;
                term *= ((j + 1) / (j + 2)) * c * c;
            }
            return value;
        }
        let lo = 1.9, hi = 13;
        for (let i = 0; i < 52; ++i) {
            const t = (lo + hi) / 2;
            if (central(t) < .95) lo = t;
            else hi = t;
        }
        return (lo + hi) / 2;
    }

    function pairedEffect(pairs, y) {
        const n = pairs.length;
        check(n >= 2, "A paired interval needs at least two pairs. You can report the design alone.");
        const d = pairs.map(([i, j]) => y[i] - y[j]);
        const diff = sum(d) / n;
        const se = Math.sqrt(sum(d.map(v => (v - diff) ** 2)) / ((n - 1) * n));
        check(d.some(v => v !== d[0]) && se > 0,
            "The paired differences have no usable variation. You can report the design alone.");
        const h = pairedCritical(n - 1) * se;
        const result = {
            treated: sum(pairs.map(([i]) => y[i])) / n,
            control: sum(pairs.map(([, j]) => y[j])) / n,
            diff, se, lo: diff - h, hi: diff + h,
            nDiscordant: d.filter(v => v !== 0).length
        };
        check(Object.values(result).every(Number.isFinite), scaleError);
        return result;
    }

    function fit({ a, vars, target, interaction, matching = null }) {
        check(Array.isArray(a) && Array.from(a).every(v => v === 0 || v === 1),
            "Specify a two-group treatment coded 0 and 1.");
        const treated = sum(a), smaller = Math.min(treated, a.length - treated);
        check(smaller >= 2, "Each group needs at least two complete observations.");
        check(["ATE", "ATT", "ATO"].includes(target), "Choose a target population.");
        check(Array.isArray(vars) && vars.length > 0, "Choose at least one baseline variable.");
        const warnings = [];
        const { rows, checks, knots, references } = model(a, vars, interaction, warnings);
        const parameters = rows[0].length;
        if (smaller < 10 * (parameters - 1))
            warnings.push("There are fewer than ten observations per model term in the smaller group. Check for overfitting.");
        const { ps, eta, L, iterations } = logistic(a, rows, treated);
        const extreme = ps.filter(e => e < .01 || e > .99).length;
        if (extreme) warnings.push("Fitted probabilities below 0.01 or above 0.99 occur in " + extreme + (extreme === 1 ? " row." : " rows."));
        check(matching == null || target === "ATT", "Matching targets the treated group. Select ATT to continue.");
        const matched = matching == null ? null : match(a, ps, eta, matching);
        const w = matched ? matched.w : ps.map((e, i) => weight(target, a[i], e));
        const groups = byGroup(a, w), totals = groups.map(sum);
        const balance = checks.map(row => diagnose(row, a, groups, totals, target));
        const result = { ps, w, balance, warnings, parameters, iterations, references, knots };
        if (matched) {
            const { pairs, width } = matched;
            result.matching = { pairs, width };
            if (pairs.length < treated)
                warnings.push("Some treated people were not matched. The comparison describes the matched treated group.");
            if (pairs.length < 2)
                warnings.push("Only one pair was found. Report this design without an outcome interval.");
            fitted.set(result, { a: a.slice(), pairs: pairs.map(pair => pair.slice()) });
        } else fitted.set(result, { a: a.slice(), ps: ps.slice(), w: w.slice(), totals, rows, target, L });
        return result;
    }

    function effect(design, y) {
        const state = fitted.get(design);
        check(state, "Refit the propensity model before estimating the effect.");
        const { a, ps, w, totals, rows, target, L } = state;
        numeric(y, a.length, "The outcome");
        if (state.pairs) return pairedEffect(state.pairs, y);
        // In a regression on treatment and an intercept, the weighted fitted
        // values are the two within-group weighted means.
        const d = y.map(v => v - y[0]);
        const mu = byGroup(a, d.map((v, i) => w[i] * v)).map((x, g) => sum(x) / totals[g]);
        for (const arm of byGroup(a, y))
            check(arm.some(x => x !== arm[0]), "One group has no variation in the outcome, so a reliable confidence interval cannot be calculated.");
        // HC0, joint estimating equations. The first term holds weights fixed.
        // The second propagates each record's logit score through the inverse
        // information and the derivative of the mean contrast.
        const base = d.map((v, i) => (a[i] ? 1 : -1) * w[i] * (v - mu[a[i]]) / totals[a[i]]);
        const gradient = new Float64Array(L.length);
        for (let i = 0; i < a.length; ++i) {
            const b = base[i] * logWeightSlope(target, a[i], ps[i]);
            for (let j = 0; j < gradient.length; ++j) gradient[j] += b * rows[i][j];
        }
        const adjustment = solve(L, gradient);
        const influence = base.map((b, i) => b + (a[i] - ps[i]) * dot(rows[i], adjustment));
        const se = Math.sqrt(dot(influence, influence));
        const diff = mu[1] - mu[0], h = 1.959963984540054 * se;
        const result = { treated: y[0] + mu[1], control: y[0] + mu[0], diff, se, lo: diff - h, hi: diff + h };
        check(Object.values(result).every(Number.isFinite), scaleError);
        check(se > 0, "The estimated standard error is zero. Check the outcome and sample.");
        return result;
    }
    globalThis.IPW = Object.freeze({ fit, effect });
})();
