# StatsDirect recipe: Funnel plot of units after a Poisson regression, with Spiegelhalter's exact limits.
# Written for the Funnel plot that follows a Poisson regression; the data and settings above come from the run.
# data: response = response, exposure = exposure, predictors... = predictors, weight = weight, unit = unit
# settings: intercept = intercept, plot = plot, target_kind = targetkind, target = target, overdispersion = overdispersion
# hand-edited: works from the rows of the model, each with its unit

# Funnel plot for comparing units (hospitals, wards) after adjustment by Poisson regression.
# Spiegelhalter DJ. Funnel plots for comparing institutional performance. Statistics in Medicine 2005;24:1185-1202.
if (!is.null(weight)) stop("A funnel plot counts each event once: fit the model without prior weights.")
unit <- as.character(unit)
timed <- !is.null(exposure)
time <- if (timed) exposure else rep(1, length(response))

# The rows the model used: complete, and with some exposure
keep <- complete.cases(response, predictors, time) & !is.na(time) & time > 0
sd_data <- as.data.frame(lapply(predictors, function(v) v[keep]), optional = TRUE)
sd_own <- tail(make.unique(c(names(sd_data), "response", "log_exposure")), 2)
sd_data[sd_own] <- list(response[keep], log(time[keep]))
sd_terms <- encodeString(names(predictors), quote = "`")
sd_terms[names(predictors) == "."] <- "I(`.`)" # an actual column, not the formula shorthand
model <- reformulate(sd_terms, response = as.name(sd_own[1]), intercept = intercept)
fit <- eval(bquote(glm(.(model), offset = .(as.name(sd_own[2])), data = sd_data, family = poisson,
                       control = glm.control(epsilon = 1e-12, maxit = 100))))

# Each unit's exposure, observed events and expected events (the sum of the model's counts over its rows),
# the units in the order in which the unit column first names them
has_unit <- !is.na(unit[keep]) & nzchar(unit[keep])
units <- droplevels(factor(unit[keep][has_unit], levels = unique(unit[!is.na(unit) & nzchar(unit)])))
exposed <- as.vector(tapply(time[keep][has_unit], units, sum))
observed <- as.vector(tapply(response[keep][has_unit], units, sum))
expected <- as.vector(tapply(fitted(fit)[has_unit], units, sum))
ratio <- observed / expected

# Rates are given per 1, 100, 1,000 and so on to 1,000,000: the smallest that brings the overall rate of the data to at least 1
counted <- !is.na(response) & !is.na(time) & time > 0
per <- c(1, 100, 1000, 10000, 100000, 1000000)
per <- if (timed) c(per[sum(response[counted]) / sum(time[counted]) * per >= 1], 1000000)[1] else 1
per_text <- if (per == 1) "" else paste(" per", formatC(per, format = "d", big.mark = ","))
overall <- per * sum(observed) / sum(exposed)
adjusted <- ratio * overall # the risk-adjusted rate

# A risk-adjusted rate is observed / expected times the overall rate, so both plots have the same limits and place the units alike
rate_plot <- timed && identical(plot, "rate")
scale <- if (rate_plot) overall else 1
theta <- if (!rate_plot) 1 else if (identical(target_kind, "typed") && !is.null(target)) target else overall
x <- expected
y <- ratio * scale

# Spiegelhalter's interpolated exact limit at cumulative probability p: (r - a) / expected events, where r is the smallest
# Poisson count whose cumulative probability under the target reaches p, and a = (F(r) - p) / f(r)
exact_limit <- function(precision, p) {
  mean <- theta / scale * precision
  r <- qpois(p, mean)
  a <- (ppois(r, mean) - p) / dpois(r, mean)
  scale * pmax(0, (r - pmin(1, pmax(0, a))) / precision)
}

# Over-dispersion (Spiegelhalter DJ. Quality and Safety in Health Care 2005;14:347-351; Spiegelhalter DJ and others.
# Journal of the Royal Statistical Society A 2012;175:1-47): each unit's z-score on the scale that stabilises the variance of
# observed / expected at 1 / (4 x), the square root; the z-scores Winsorised at 10%,
# phi their mean square, and tau2 the additive variance between units by the method of moments
phi <- NA_real_
tau2 <- 0
if (isTRUE(overdispersion)) {
  w <- 4 * x
  z <- (sqrt(ratio) - sqrt(theta / scale)) * sqrt(w)
  z <- pmin(pmax(z, quantile(z, 0.1, names = FALSE)), quantile(z, 0.9, names = FALSE))
  phi <- mean(z^2)
  if (length(z) * phi > length(z) - 1) tau2 <- (length(z) * phi - (length(z) - 1)) / (sum(w) - sum(w^2) / sum(w))
}
# with over-dispersion the limits are worked out on the stabilised scale and brought back to the scale of the plot
limits <- function(precision, tail) {
  if (tau2 > 0) {
    half <- qnorm(1 - tail) * sqrt(1 / (4 * precision) + tau2)
    scale * cbind(pmax(0, sqrt(theta / scale) - half)^2, (sqrt(theta / scale) + half)^2)
  } else cbind(exact_limit(precision, tail), exact_limit(precision, 1 - tail))
}
inner <- limits(x, 0.025)
outer <- limits(x, 0.001)
# A unit is marked only where its own number of events is beyond the limit too. The lines run between whole numbers of events,
# so a unit can lie just outside a line by less than one event.
count_at <- function(p) qpois(p, theta / scale * x)
above <- function(tail) y > limits(x, tail)[, 2] & observed > count_at(1 - tail) + 1e-6
below <- function(tail) y < limits(x, tail)[, 1] & observed < count_at(tail) - 1e-6
flag <- ifelse(above(0.001), "above 99.8% limit", ifelse(above(0.025), "above 95% limit",
        ifelse(below(0.001), "below 99.8% limit", ifelse(below(0.025), "below 95% limit", ""))))

six <- function(v) formatC(v, digits = 6, format = "f")
plain <- function(v) format(v, digits = 10, scientific = FALSE)
cat("Funnel plot: ", if (rate_plot) paste0("risk-adjusted rate", per_text) else "observed/expected", " against expected events\n", sep = "")
cat("units =", length(observed), " events =", sum(observed), " expected =", six(sum(expected)), " target =", six(theta), "\n")
if (timed) cat("exposure = ", plain(sum(exposed)), "  overall rate", per_text, " = ", six(overall), "\n", sep = "")
if (isTRUE(overdispersion)) cat("over-dispersion: phi =", six(phi), " tau squared =", six(tau2), "\n")
cat("unit,", if (timed) "exposure,", "observed, expected, observed/expected,", if (timed) "risk-adjusted rate,", "95% limits, 99.8% limits\n")
for (i in seq_along(observed))
  cat(levels(units)[i], if (timed) plain(exposed[i]), observed[i], six(expected[i]), six(ratio[i]), if (timed) six(adjusted[i]),
      six(inner[i, 1]), six(inner[i, 2]), six(outer[i, 1]), six(outer[i, 2]), flag[i], "\n")

# The plot: the units, the target, and the 95% (dashed) and 99.8% limits across the range of the units
grid <- seq(max(expected) / 2000, max(expected), length.out = 300)
grid_inner <- limits(grid, 0.025)
grid_outer <- limits(grid, 0.001)
widest <- limits(min(x), 0.001)
# The limits rise without end as the expected events go to none. Where those of the smallest unit would press the
# units together at the bottom, the plot ends at its highest unit, or at the limit of the middle unit where that is higher.
needed <- max(y, theta, limits(median(x), 0.001)[2])
if (widest[2] > 1.5 * needed) widest[2] <- needed
plot(x, y, xlim = c(0, max(x)), ylim = range(y, widest, theta), pch = 16, xlab = "Expected events",
     ylab = if (rate_plot) paste0("Risk-adjusted rate", per_text) else "Observed / expected", main = "Funnel plot")
abline(h = theta)
matlines(grid, grid_inner, lty = 2, col = "black")
matlines(grid, grid_outer, lty = 1, col = "red")
beyond <- above(0.001) | below(0.001)
if (any(beyond)) text(x[beyond], y[beyond], levels(units)[beyond], pos = 4, cex = 0.8)
