# StatsDirect recipe: Unpaired t test, with equal and unequal variances, as the help shows it in R.
# From the help's R code (parametric_methods/unpaired_t.htm); the data and settings above come from the run.
# data: high, low
# settings: confidence = gamma
# hand-edited: the confidence level and the data come from the run, as the header says

# Unpaired t test: the StatsDirect help example (Armitage and Berry 1994, weight
# gain of 19 rats on high or low protein diets) in R

# R's standard test, first assuming equal variances and then not (R's default,
# the Welch test, whose t and df are StatsDirect's t(d) and its fractional df).
# Each gives t, df, the two sided P and the confidence interval.
high <- high[!is.na(high)]
low <- low[!is.na(low)]
if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95
pct <- paste0(100 * confidence, "%")
alpha <- 1 - confidence
# A large common level can make t.test reject two varying samples. Subtract
# it before calculating the tests, then report both means on the input scale.
limits <- range(high, low)
# Subtraction is exact for same-sign readings within a factor of two.
# The gap between groups can dwarf the variation within either group.
origin <- if (diff(limits) <= min(abs(limits))) limits[1] else 0
high_diff <- high - origin
low_diff <- low - origin
both_constant <- var(high_diff) == 0 && var(low_diff) == 0
if (!both_constant) {
  equal <- t.test(high_diff, low_diff, var.equal = TRUE, conf.level = confidence)
  unequal <- t.test(high_diff, low_diff, conf.level = confidence)
  equal$data.name <- unequal$data.name <- "high and low"
  equal$estimate <- equal$estimate + origin
  unequal$estimate <- unequal$estimate + origin
  print(equal)
  print(unequal)
}

# The F test that StatsDirect uses to compare the variances
compare_variances <- var(high_diff) > 0 && var(low_diff) > 0
if (compare_variances) {
  f <- var.test(high_diff, low_diff, conf.level = confidence)
  f$data.name <- "high and low"
  print(f)
}

# The report's other lines, to 6 decimal places
six <- function(x) formatC(x, digits = 6, format = "f", drop0trailing = TRUE)
if (!exists("high_title")) high_title <- "high"
if (!exists("low_title")) low_title <- "low"
cat(sprintf("Mean of %s = %s  (n = %d)\n", high_title, six(mean(high)), length(high)))
cat(sprintf("Mean of %s = %s  (n = %d)\n", low_title, six(mean(low)), length(low)))
delta <- mean(high_diff) - mean(low_diff)
report <- function(r, label) {
  cat(label, "\n")
  cat("Combined standard error =", six(r$stderr), "\n")
  cat(sprintf("One sided P = %.4f\n", r$p.value / 2))
  # Power at the selected significance level to detect the difference seen, from
  # the noncentral t distribution: the noncentrality parameter is the t observed
  tc <- qt(1 - alpha / 2, r$parameter)
  pw <- pt(-tc, r$parameter, ncp = r$statistic) +
        pt(tc, r$parameter, ncp = r$statistic, lower.tail = FALSE)
  cat(sprintf("Power (for %g%% significance) = %.2f%%\n", 100 * alpha, 100 * pw))
}
if (both_constant) {
  cat("The t tests cannot be made because neither sample varies.\n")
  cat("Assuming equal variances\nCombined standard error = 0\ndf =", length(high) + length(low) - 2L, "\n")
  cat("t = *  One sided P = *  Two sided P = *\n")
  cat(pct, "confidence interval for difference between means =", six(delta), "to", six(delta), "\n")
  cat("Power = *\nAssuming unequal variances\nCombined standard error = 0\ndf = *\n")
  cat("t(d) = *  One sided P = *  Two sided P = *\n")
  cat(pct, "confidence interval for difference between means = * to *\nPower = *\n")
} else {
  report(equal, "Assuming equal variances")
  report(unequal, "Assuming unequal variances")
}
if (compare_variances) {
  cat("Two sided F test is", if (f$p.value < 0.05) "significant" else "not significant", "\n")
} else cat("F test not calculated because a sample variance is zero.\n")
