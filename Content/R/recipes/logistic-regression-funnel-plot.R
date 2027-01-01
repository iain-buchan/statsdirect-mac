# StatsDirect recipe: Funnel plot of units after a logistic regression, with Spiegelhalter's exact limits.
# Written for the Funnel plot that follows a logistic regression; the data and settings above come from the run.
# data: total = total, responders = response, predictors... = predictors, weight = weight, unit = unit
# settings: intercept = intercept, plot = plot, target_kind = targetkind, target = target, overdispersion = overdispersion, least_cases = leastcases
# hand-edited: works from the rows of the model, each with its unit, not from merged covariate patterns

# Funnel plot for comparing units (hospitals, surgeons) after risk adjustment by logistic regression.
# Spiegelhalter DJ. Funnel plots for comparing institutional performance. Statistics in Medicine 2005;24:1185-1202.
if (!is.null(weight)) stop("A funnel plot counts each case once: fit the model without prior weights.")
if (is.null(total)) total <- rep(1, length(responders))
unit <- as.character(unit)

# The rows the model used: complete, and with at least one case
keep <- complete.cases(responders, total, predictors) & !is.na(total) & total > 0
sd_data <- as.data.frame(lapply(predictors, function(v) v[keep]), optional = TRUE)
sd_own <- tail(make.unique(c(names(sd_data), "responders", "nonresponders")), 2)
sd_data[sd_own] <- list(responders[keep], total[keep] - responders[keep])
sd_terms <- encodeString(names(predictors), quote = "`")
sd_terms[names(predictors) == "."] <- "I(`.`)" # an actual column, not the formula shorthand
model <- reformulate(sd_terms, response = call("cbind", as.name(sd_own[1]), as.name(sd_own[2])), intercept = intercept)
fit <- glm(model, data = sd_data, family = binomial, control = glm.control(epsilon = 1e-12, maxit = 100))

# Each unit's cases, observed events and expected events (the sum of the model's probabilities over its cases),
# the units in the order in which the unit column first names them
has_unit <- !is.na(unit[keep]) & nzchar(unit[keep])
units <- droplevels(factor(unit[keep][has_unit], levels = unique(unit[!is.na(unit) & nzchar(unit)])))
cases <- as.vector(tapply(total[keep][has_unit], units, sum))
observed <- as.vector(tapply(responders[keep][has_unit], units, sum))
expected <- as.vector(tapply((total[keep] * fitted(fit))[has_unit], units, sum))
overall <- sum(observed) / sum(cases)
ratio <- observed / expected
adjusted <- ratio * overall # the risk-adjusted proportion

proportion_plot <- is.null(plot) || plot != "ratio"
theta <- if (!proportion_plot) 1 else if (identical(target_kind, "typed") && !is.null(target)) target else overall
x <- if (proportion_plot) cases else expected
y <- if (proportion_plot) adjusted else ratio

# The events are the outcomes of cases, so the limits are binomial on both plots. The limits of the risk-adjusted proportion go
# by the number of cases, as if all were of average risk; those of observed / expected follow the risk of the cases. Observed / expected times the overall proportion is
# a proportion: that of the expected / overall cases that have as many expected events at the overall proportion. Their number is
# seldom whole, and the incomplete beta function gives the binomial distribution for it too.
scale <- if (proportion_plot) 1 else overall
chance <- theta * scale
size <- function(precision) if (proportion_plot) round(precision) else precision / scale
cdf <- function(r, n) pbeta(1 - chance, pmax(n - r, 0), r + 1)
count_at <- function(p, n) { r <- qbinom(p, floor(n), chance); r + (cdf(r, n) < p) } # the smallest count that reaches p

# Spiegelhalter's interpolated exact limit at cumulative probability p: (r - a) / precision, where r is the smallest
# count whose cumulative probability under the target reaches p, and a = (F(r) - p) / f(r)
exact_limit <- function(precision, p) {
  n <- size(precision)
  r <- count_at(p, n)
  a <- (cdf(r, n) - p) / (cdf(r, n) - cdf(r - 1, n))
  limit <- pmax(0, (r - pmin(1, pmax(0, a))) / precision)
  if (proportion_plot) pmin(1, limit) else limit
}

# Over-dispersion (Spiegelhalter DJ. Quality and Safety in Health Care 2005;14:347-351; Spiegelhalter DJ and others.
# Journal of the Royal Statistical Society A 2012;175:1-47): each unit's z-score on the scale that stabilises the variance of
# its proportion at 1 / (4 n), the arcsine of the square root; the z-scores Winsorised at 10%,
# phi their mean square, and tau2 the additive variance between units by the method of moments
stabilise <- function(v) asin(sqrt(pmin(1, pmax(0, v))))
phi <- NA_real_
tau2 <- 0
if (isTRUE(overdispersion)) {
  w <- 4 * x / scale
  z <- (stabilise(y * scale) - stabilise(chance)) * sqrt(w)
  z <- pmin(pmax(z, quantile(z, 0.1, names = FALSE)), quantile(z, 0.9, names = FALSE))
  phi <- mean(z^2)
  if (length(z) * phi > length(z) - 1) tau2 <- (length(z) * phi - (length(z) - 1)) / (sum(w) - sum(w^2) / sum(w))
}
# with over-dispersion the limits are worked out on the stabilised scale and brought back to the scale of the plot
limits <- function(precision, tail) {
  if (tau2 > 0) {
    half <- qnorm(1 - tail) * sqrt(scale / (4 * precision) + tau2)
    low <- pmax(0, stabilise(chance) - half)
    high <- pmin(pi / 2, stabilise(chance) + half)
    cbind(sin(low)^2, sin(high)^2) / scale
  } else cbind(exact_limit(precision, tail), exact_limit(precision, 1 - tail))
}
inner <- limits(x, 0.025)
outer <- limits(x, 0.001)
# A unit is marked only where its own number of events is beyond the limit too. The lines run between whole numbers of events,
# so a unit can lie just outside a line by less than one event: one event in its only case, for example.
above <- function(tail) y > limits(x, tail)[, 2] & y * x > count_at(1 - tail, size(x)) + 1e-6
below <- function(tail) y < limits(x, tail)[, 1] & y * x < count_at(tail, size(x)) - 1e-6
flag <- ifelse(above(0.001), "above 99.8% limit", ifelse(above(0.025), "above 95% limit",
        ifelse(below(0.001), "below 99.8% limit", ifelse(below(0.025), "below 95% limit", ""))))

six <- function(v) formatC(v, digits = 6, format = "f")
cat("Funnel plot:", if (proportion_plot) "risk-adjusted proportion against number of cases" else "observed/expected against expected events", "\n")
cat("units =", length(cases), " cases =", sum(cases), " events =", sum(observed), " expected =", six(sum(expected)), "\n")
cat("overall proportion =", six(overall), " target =", six(theta), "\n")
if (isTRUE(overdispersion)) cat("over-dispersion: phi =", six(phi), " tau squared =", six(tau2), "\n")
cat("unit, cases, observed, expected, observed/expected, risk-adjusted proportion, 95% limits, 99.8% limits\n")
for (i in seq_along(cases))
  cat(levels(units)[i], cases[i], observed[i], six(expected[i]), six(ratio[i]), six(adjusted[i]),
      six(inner[i, 1]), six(inner[i, 2]), six(outer[i, 1]), six(outer[i, 2]), flag[i], "\n")

# The plot: the units, the target, and the 95% (dashed) and 99.8% limits across the range of the units.
# Units with fewer cases than least_cases are left off the plot alone: they are in everything above.
if (is.null(least_cases)) least_cases <- 1
shown <- cases >= least_cases
if (!any(shown)) stop("The plot would be empty: no unit has ", least_cases, " cases or more.")
left_out <- if (all(shown)) "" else paste0(" (units with fewer than ", least_cases, " cases not shown)")
grid <- if (proportion_plot) seq(1, max(cases)) else seq(max(expected) / 2000, max(expected), length.out = 300)
grid_inner <- limits(grid, 0.025)
grid_outer <- limits(grid, 0.001)
widest <- limits(min(x[shown]), 0.001)
# The limits of observed / expected rise without end as the expected events go to none. Where those of the smallest unit would press the
# units together at the bottom, the plot ends at its highest unit, or at the limit of the middle unit where that is higher.
needed <- max(y[shown], theta, limits(median(x[shown]), 0.001)[2])
if (!proportion_plot && widest[2] > 1.5 * needed) widest[2] <- needed
plot(x[shown], y[shown], xlim = c(0, max(x[shown])), ylim = range(y[shown], widest, theta), pch = 16,
     xlab = paste0(if (proportion_plot) "Number of cases" else "Expected events", left_out),
     ylab = if (proportion_plot) "Risk-adjusted proportion" else "Observed / expected", main = "Funnel plot")
abline(h = theta)
matlines(grid, grid_inner, lty = 2, col = "black")
matlines(grid, grid_outer, lty = 1, col = "red")
beyond <- shown & (above(0.001) | below(0.001))
if (any(beyond)) text(x[beyond], y[beyond], levels(units)[beyond], pos = 4, cex = 0.8)
