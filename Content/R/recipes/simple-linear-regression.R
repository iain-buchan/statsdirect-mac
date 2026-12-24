# StatsDirect recipe: Simple linear regression with its limits, as the help shows it in R.
# From the help's R code (regression_and_correlation/simple_linear.htm); the data and settings above come from the run.
# data: increase, weight
# settings: confidence = gamma
# hand-edited: the confidence level and the data come from the run, as the header says

# Simple linear regression and correlation: the StatsDirect help example (Armitage
# and Berry 1994, birth weight and percentage weight gain of 32 babies) in R

# R's standard regression: the coefficients, their standard errors and t tests
keep <- complete.cases(increase, weight)
increase <- increase[keep]
weight <- weight[keep]
if (!is.null(confidence) && !is.na(confidence) && confidence <= 0) stop("Confidence must be greater than zero.")
if (is.null(confidence) || !is.finite(confidence) || confidence >= 1) confidence <- 0.95
pct <- paste0(100 * confidence, "%")
fit <- lm(increase ~ weight)
print(summary(fit))
print(confint(fit, level = confidence))

# R's correlation test gives r, its Fisher z interval, t and the two sided P
ct <- if (length(weight) > 2) cor.test(weight, increase, conf.level = confidence) else
  list(estimate = cor(weight, increase))   # with two points r is 1 or -1, and there is nothing to test
print(ct)

# The report's lines to 6 places
six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
b <- if (length(unique(weight)) > 1) coef(fit) else c(NA, NA)   # no line can be given when the predictor has one value
n <- length(weight)
if (!exists("increase_title")) increase_title <- "increase"
if (!exists("weight_title")) weight_title <- "weight"
cat("Equation:", increase_title, "=", six(b[2]), weight_title, if (isTRUE(b[1] < 0)) "-" else "+", six(abs(b[1])), "\n")
# no limits can be given when either variable has one value throughout
limits <- if (min(increase) < max(increase)) confint(fit, level = confidence)[2, ] else c(NA, NA)
cat(pct, "CI for population value of slope =", six(limits[1]), "to", six(limits[2]), "\n")
cat("R squared =", six(ct$estimate^2), "\n")

# Power of the test of r at the selected significance level: Fisher's z is about normal with
# standard deviation 1 / root(n - 3), so the power against zero is the two tails
# beyond the critical points
z <- abs(atanh(ct$estimate)) * sqrt(n - 3)
alpha <- 1 - confidence
critical <- qnorm(1 - alpha / 2)
power <- pnorm(z - critical) + pnorm(-z - critical)
power_shown <- if (is.na(power)) "*" else if (power > 0.9999) "> 99.99%" else if (power < 0.0001) "< 0.01%" else sprintf("= %.2f%%", 100 * power)
cat(sprintf("Power (for %g%% significance)", 100 * alpha), power_shown, "\n")
