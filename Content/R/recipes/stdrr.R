# StatsDirect recipe: Standardized rates of two groups compared, as the help shows them in R.
# From the help's R code (rates/standardize_compare_two_rates.htm); the data and settings above come from the run.
# data: a = a, pt1 = pt1, b = b, pt2 = pt2, ref = ref, strata = strata
# settings: per = nunit, confidence = cco, model = model

per <- as.numeric(per)
if (!exists("model", inherits = FALSE) || is.null(model)) model <- "poisson"
if (is.null(ref)) ref <- pt2   # the reference population: the non-exposed group when none is given
if (is.null(strata)) strata <- paste("Stratum", seq_along(a))
blank <- is.na(strata) | !nzchar(trimws(strata))
strata[blank] <- paste("stratum", which(blank))
keep <- complete.cases(a, pt1, b, pt2, ref)   # a stratum with a blank is left out
a <- a[keep]
pt1 <- pt1[keep]
b <- b[keep]
pt2 <- pt2[keep]
ref <- ref[keep]
strata <- strata[keep]
# Standardize and compare two rates: the StatsDirect help example (Newman 2001, deaths
# in a cohort of men treated for schizophrenia and in the Alberta population, in eight
# age strata; the test workbook's Rates worksheet columns d1, pt1, d2, pt2, ref and
# age strata) in R
pct <- paste0(100 * confidence, "%")
k <- length(a)
z <- qnorm((1 + confidence) / 2)     # for 95% confidence intervals
six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))

# With the Poisson model R's standard test compares the two crude rates: its estimate is the
# ratio of the rates and its confidence interval is the exact one of the report, from the
# binomial distribution of the exposed deaths among all deaths, conditional on their total.
# With the binomial model the rates are proportions, and the interval of their ratio is
# Koopman's: the ratios whose score statistic is within the normal quantile.
koopman <- function(x1, n1, x0, n0, level) {
  z <- qnorm((1 + level) / 2)
  if (x1 == n1 && x0 == n0) return(c(n1 / (n1 + z^2), (n0 + z^2) / n0))   # everybody in both groups
  score <- function(theta) {
    A <- (n0 + n1) * theta
    B <- (x0 + n1) * theta + x1 + n0
    # the constrained estimate of the second proportion; neither proportion can be above 1
    p0 <- min(2 * (x0 + x1) / (B + sqrt(max(0, B^2 - 4 * A * (x0 + x1)))), 1, 1 / theta)
    p1 <- theta * p0
    (x1 / n1 - theta * x0 / n0) / sqrt(p1 * (1 - p1) / n1 + theta^2 * p0 * (1 - p0) / n0)
  }
  limit <- function(target) exp(uniroot(function(l) score(exp(l)) - target, c(-60, 60), tol = 1e-12)$root)
  c(if (x1 == 0) 0 else limit(z), if (x0 == 0) Inf else limit(-z))
}
ratio_limits <- function(x1, n1, x0, n0) {   # not available without an event
  if (x1 + x0 == 0) c(NA, NA) else if (model == "poisson") c(poisson.test(c(x1, x0), c(n1, n0), conf.level = confidence)$conf.int) else
    koopman(x1, n1, x0, n0, confidence)
}
if (model == "poisson" && sum(a) + sum(b) > 0) print(poisson.test(c(sum(a), sum(b)), c(sum(pt1), sum(pt2)), conf.level = confidence))
crude_ratio <- (sum(a) / sum(pt1)) / (sum(b) / sum(pt2))
crude_limits <- ratio_limits(sum(a), sum(pt1), sum(b), sum(pt2))

# The ratio of the rates of each stratum with the same interval; the weight of a stratum is
# its share of the reference population
rr <- (a / pt1) / (b / pt2)
exact <- sapply(1:k, function(i) ratio_limits(a[i], pt1[i], b[i], pt2[i]))
w <- ref / sum(ref)
cat("Stratum rate ratios with", if (model == "poisson") "exact Poisson" else "Koopman", pct, "CI and weights\n")
print(data.frame(stratum = c(1:k, "All"), RR = six(c(rr, crude_ratio)),
                 lower = six(c(exact[1, ], crude_limits[1])),
                 upper = six(c(exact[2, ], crude_limits[2])), weight = six(c(w, 1)),
                 label = c(strata, "All (crude)")), row.names = FALSE)

# The crude rates with exact intervals: poisson.test on one count gives the same limits as the
# chi-square (gamma) quantiles of the report's formula; those of a proportion are the exact
# limits of binom.test, from the beta distribution, since a sum of person-time need not be a
# whole number
crude_ci <- function(events, time) {
  if (model == "poisson") {
    r <- poisson.test(events, time, conf.level = confidence)
    return(per * c(r$estimate, r$conf.int))
  }
  tail <- (1 - confidence) / 2
  per * c(events / time, if (events == 0) 0 else qbeta(tail, events, time - events + 1),
          if (events >= time) 1 else qbeta(tail, events + 1, time - events, lower.tail = FALSE))
}
e <- crude_ci(sum(a), sum(pt1))
cat("Crude rate exposed =", six(e[1]), "\n")
cat("Exact", pct, "CI =", six(e[2]), "to", six(e[3]), "\n")
ne <- crude_ci(sum(b), sum(pt2))
cat("Crude rate not exposed =", six(ne[1]), "\n")
cat("Exact", pct, "CI =", six(ne[2]), "to", six(ne[3]), "\n")

# Base R has no standardisation function, so the directly standardised rates follow
# the formulae above: each population's stratum rates weighted by the reference
# population, with the Poisson variance of that weighted sum (Chiang), or the variance of
# proportions with the binomial model, and a normal interval; the ratio of the two rates has a normal interval on the log scale
dsr <- function(events, time) {
  rate <- sum(w * events / time)
  v <- sum(w^2 * events / time^2 * if (model == "poisson") 1 else 1 - events / time)
  c(rate = rate, v = v, lower = rate - z * sqrt(v), upper = rate + z * sqrt(v))
}
s1 <- dsr(a, pt1)
s2 <- dsr(b, pt2)
cat("Standardized rate exposed =", six(per * s1["rate"]), "\n")
cat("Approximate", pct, "CI =", six(per * s1["lower"]), "to", six(per * s1["upper"]), "\n")
cat("Standardized rate not exposed =", six(per * s2["rate"]), "\n")
cat("Approximate", pct, "CI =", six(per * s2["lower"]), "to", six(per * s2["upper"]), "\n")
srr <- s1["rate"] / s2["rate"]
se_log <- if (min(s1["rate"], s2["rate"]) > 0) sqrt(s1["v"] / s1["rate"]^2 + s2["v"] / s2["rate"]^2) else NA   # no interval if a rate is 0
cat("Standardized rate ratio =", six(srr), "\n")
cat("Approximate", pct, "CI =", six(exp(log(srr) - z * se_log)), "to",
    six(exp(log(srr) + z * se_log)), "\n")

# The plot that follows in the report: each stratum's rate ratio and exact interval,
# a square that grows with the stratum's weight, then the crude and the standardized
# ratios as diamonds, on a log scale with a line at a ratio of one
# (a log axis cannot show a limit of 0 or an infinite one: the line runs to the edge)
est <- c(rr, crude_ratio, srr)
lower <- c(exact[1, ], crude_limits[1], exp(log(srr) - z * se_log))
upper <- c(exact[2, ], crude_limits[2], exp(log(srr) + z * se_log))
y <- (k + 2):1
par(mar = c(5, 7, 4, 2))
shown <- function(x) x[is.finite(x) & x > 0]
xlim <- range(1, shown(lower), shown(upper), shown(est))
plot(NA, xlim = xlim, ylim = c(0.5, k + 2.5), log = "x", yaxt = "n",
     ylab = "", xlab = paste0("rate ratio (", pct, " confidence interval)"),
     main = "Stratified rate ratio plot (direct standardization)")
axis(2, at = y, labels = c(strata, "All (crude)", "Standardized"), las = 1,
     tick = FALSE)
abline(v = 1, lty = 3)
segments(pmax(lower, xlim[1]), y, pmin(upper, xlim[2]), y)
drawn <- ifelse(is.finite(est) & est > 0, est, NA)
points(drawn[1:k], y[1:k], pch = 15, cex = 0.5 + 2 * sqrt(w / max(w)))
points(drawn[k + 1:2], y[k + 1:2], pch = 18, cex = 2.5)
abline(v = drawn[k + 2], lty = 2)
