# StatsDirect recipe: Funnel plot of units after a logistic regression, with Spiegelhalter's exact limits.
# Written for the Funnel plot that follows a logistic regression; the data and settings above come from the run.
# data: total = total, responders = response, predictors... = predictors, weight = weight, unit = unit
# settings: intercept = intercept, plot = plot, target_kind = targetkind, target = target, overdispersion = overdispersion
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

# Spiegelhalter's interpolated exact limit at cumulative probability p: (r - a) / precision, where r is the smallest
# count whose cumulative probability under the target reaches p, and a = (F(r) - p) / f(r)
exact_limit <- function(precision, p) {
  if (proportion_plot) {
    size <- round(precision)
    r <- qbinom(p, size, theta)
    a <- (pbinom(r, size, theta) - p) / dbinom(r, size, theta)
    pmin(1, pmax(0, (r - pmin(1, pmax(0, a))) / size))
  } else {
    r <- qpois(p, theta * precision)
    a <- (ppois(r, theta * precision) - p) / dpois(r, theta * precision)
    pmax(0, (r - pmin(1, pmax(0, a))) / precision)
  }
}

# Over-dispersion (Spiegelhalter DJ. Quality and Safety in Health Care 2005;14:347-351; Spiegelhalter DJ and others.
# Journal of the Royal Statistical Society A 2012;175:1-47): each unit's z-score on the scale that stabilises its variance
# at 1 / (4 x), the arcsine square root of a proportion or the square root of a ratio; the z-scores Winsorised at 10%,
# phi their mean square, and tau2 the additive variance between units by the method of moments
stabilise <- function(v) if (proportion_plot) asin(sqrt(pmin(1, pmax(0, v)))) else sqrt(pmax(0, v))
phi <- NA_real_
tau2 <- 0
if (isTRUE(overdispersion)) {
  z <- (stabilise(y) - stabilise(theta)) * 2 * sqrt(x)
  z <- pmin(pmax(z, quantile(z, 0.1, names = FALSE)), quantile(z, 0.9, names = FALSE))
  phi <- mean(z^2)
  w <- 4 * x
  if (length(z) * phi > length(z) - 1) tau2 <- (length(z) * phi - (length(z) - 1)) / (sum(w) - sum(w^2) / sum(w))
}
# with over-dispersion the limits are worked out on the stabilised scale and brought back to the scale of the plot
limits <- function(precision, tail) {
  if (tau2 > 0) {
    half <- qnorm(1 - tail) * sqrt(1 / (4 * precision) + tau2)
    low <- pmax(0, stabilise(theta) - half)
    high <- stabilise(theta) + half
    if (proportion_plot) cbind(sin(low)^2, sin(pmin(pi / 2, high))^2) else cbind(low^2, high^2)
  } else cbind(exact_limit(precision, tail), exact_limit(precision, 1 - tail))
}
inner <- limits(x, 0.025)
outer <- limits(x, 0.001)
# A unit is marked only where its own number of events is beyond the limit too. The lines run between whole numbers of events,
# so a unit can lie just outside a line by less than one event: one event in its only case, for example.
count_at <- function(p) if (proportion_plot) qbinom(p, round(x), theta) else qpois(p, theta * x)
above <- function(tail) y > limits(x, tail)[, 2] & y * x > count_at(1 - tail) + 1e-6
below <- function(tail) y < limits(x, tail)[, 1] & y * x < count_at(tail) - 1e-6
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

# The plot: the units, the target, and the 95% (dashed) and 99.8% limits across the range of the units
grid <- if (proportion_plot) seq(1, max(cases)) else seq(max(expected) / 2000, max(expected), length.out = 300)
grid_inner <- limits(grid, 0.025)
grid_outer <- limits(grid, 0.001)
widest <- limits(min(x), 0.001)
plot(x, y, xlim = c(0, max(x)), ylim = range(y, widest, theta), pch = 16,
     xlab = if (proportion_plot) "Number of cases" else "Expected events",
     ylab = if (proportion_plot) "Risk-adjusted proportion" else "Observed / expected", main = "Funnel plot")
abline(h = theta)
matlines(grid, grid_inner, lty = 2, col = "black")
matlines(grid, grid_outer, lty = 1, col = "red")
beyond <- above(0.001) | below(0.001)
if (any(beyond)) text(x[beyond], y[beyond], levels(units)[beyond], pos = 4, cex = 0.8)
