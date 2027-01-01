# StatsDirect recipe: Funnel plot of the units' proportions of events, with Spiegelhalter's exact limits.
# Written for Funnel in the Graphics menu; the data and settings above come from the run.
# data: unit = unit, events = events, total = total, outcome = outcome
# settings: target_kind = targetkind, target = target, overdispersion = overdispersion, least_cases = leastcases
# hand-edited: grouped or individual data, whichever the run used

# Funnel plot for comparing the proportions of units (hospitals, surgeons), without adjustment for risk.
# Spiegelhalter DJ. Funnel plots for comparing institutional performance. Statistics in Medicine 2005;24:1185-1202.
unit <- as.character(unit)
if (is.null(total)) { # individual data: each row is one case, with an outcome of 1 (event) or 0 (no event)
  events <- outcome
  total <- rep(1, length(outcome))
}

# Each unit's cases and events, over its complete rows, the units in the order in which the unit column first names them
named <- !is.na(unit) & nzchar(unit)
keep <- named & !is.na(events) & !is.na(total) & total > 0
stopifnot(all(events[keep] <= total[keep]))
units <- droplevels(factor(unit[keep], levels = unique(unit[named])))
cases <- as.vector(tapply(total[keep], units, sum))
observed <- as.vector(tapply(events[keep], units, sum))
labels <- levels(units)
# the last line of a pivot table, which holds the totals of its other lines, is not a unit
if (is.null(outcome) && length(labels) > 2) {
  totals <- grepl("total", labels, ignore.case = TRUE) & 2 * cases == sum(cases) & 2 * observed == sum(observed)
  if (any(totals)) {
    unit_rows <- seq_along(labels) != which(totals)[1]
    labels <- labels[unit_rows]
    cases <- cases[unit_rows]
    observed <- observed[unit_rows]
  }
}
proportion <- observed / cases
overall <- sum(observed) / sum(cases)
theta <- if (identical(target_kind, "typed") && !is.null(target)) target else overall

# Spiegelhalter's interpolated exact limit at cumulative probability p: (r - a) / n, where r is the smallest count
# whose cumulative binomial probability under the target reaches p, and a = (F(r) - p) / f(r)
exact_limit <- function(n, p) {
  r <- qbinom(p, n, theta)
  a <- (pbinom(r, n, theta) - p) / dbinom(r, n, theta)
  pmin(1, pmax(0, (r - pmin(1, pmax(0, a))) / n))
}

# Over-dispersion (Spiegelhalter DJ. Quality and Safety in Health Care 2005;14:347-351; Spiegelhalter DJ and others.
# Journal of the Royal Statistical Society A 2012;175:1-47): each unit's z-score on the arcsine square root scale, where
# the variance of a proportion of n cases is 1 / (4 n); the z-scores Winsorised at 10%, phi their mean square, and tau2
# the additive variance between units by the method of moments
arcsine <- function(p) asin(sqrt(pmin(1, pmax(0, p))))
phi <- NA_real_
tau2 <- 0
if (isTRUE(overdispersion)) {
  z <- (arcsine(proportion) - arcsine(theta)) * 2 * sqrt(cases)
  z <- pmin(pmax(z, quantile(z, 0.1, names = FALSE)), quantile(z, 0.9, names = FALSE))
  phi <- mean(z^2)
  w <- 4 * cases
  if (length(z) * phi > length(z) - 1) tau2 <- (length(z) * phi - (length(z) - 1)) / (sum(w) - sum(w^2) / sum(w))
}
# with over-dispersion the limits are worked out on the arcsine square root scale and brought back to proportions
limits <- function(n, tail) {
  if (tau2 > 0) {
    half <- qnorm(1 - tail) * sqrt(1 / (4 * n) + tau2)
    cbind(sin(pmax(0, arcsine(theta) - half))^2, sin(pmin(pi / 2, arcsine(theta) + half))^2)
  } else cbind(exact_limit(n, tail), exact_limit(n, 1 - tail))
}
inner <- limits(cases, 0.025)
outer <- limits(cases, 0.001)
# A unit is marked only where its own number of events is beyond the limit too. The lines run between whole numbers of events,
# so a unit can lie just outside a line by less than one event: one event in its only case, for example.
above <- function(tail) proportion > limits(cases, tail)[, 2] & observed > qbinom(1 - tail, cases, theta)
below <- function(tail) proportion < limits(cases, tail)[, 1] & observed < qbinom(tail, cases, theta)
flag <- ifelse(above(0.001), "above 99.8% limit", ifelse(above(0.025), "above 95% limit",
        ifelse(below(0.001), "below 99.8% limit", ifelse(below(0.025), "below 95% limit", ""))))

six <- function(v) formatC(v, digits = 6, format = "f")
cat("Funnel plot of proportions\n")
cat("units =", length(cases), " cases =", sum(cases), " events =", sum(observed), "\n")
cat("overall proportion =", six(overall), " target =", six(theta), "\n")
if (isTRUE(overdispersion)) cat("over-dispersion: phi =", six(phi), " tau squared =", six(tau2), "\n")
cat("unit, cases, events, proportion, 95% limits, 99.8% limits\n")
for (i in seq_along(cases))
  cat(labels[i], cases[i], observed[i], six(proportion[i]),
      six(inner[i, 1]), six(inner[i, 2]), six(outer[i, 1]), six(outer[i, 2]), flag[i], "\n")

# The plot: the units, the target, and the 95% (dashed) and 99.8% limits across the range of the units.
# Units with fewer cases than least_cases are left off the plot alone: they are in everything above.
if (is.null(least_cases)) least_cases <- 1
shown <- cases >= least_cases
if (!any(shown)) stop("The plot would be empty: no unit has ", least_cases, " cases or more.")
left_out <- if (all(shown)) "" else paste0(" (units with fewer than ", least_cases, " cases not shown)")
grid <- unique(round(seq(1, max(cases), length.out = min(max(cases), 2000))))
plot(cases[shown], proportion[shown], xlim = c(0, max(cases)), ylim = range(proportion[shown], limits(min(cases[shown]), 0.001), theta), pch = 16,
     xlab = paste0("Number of cases", left_out), ylab = "Proportion", main = "Funnel plot")
abline(h = theta)
matlines(grid, limits(grid, 0.025), lty = 2, col = "black")
matlines(grid, limits(grid, 0.001), lty = 1, col = "red")
beyond <- shown & (above(0.001) | below(0.001))
if (any(beyond)) text(cases[beyond], proportion[beyond], labels[beyond], pos = 4, cex = 0.8)
