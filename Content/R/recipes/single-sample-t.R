# StatsDirect recipe: Single sample t test against a population mean, as the help shows it in R.
# From the help's R code (parametric_methods/single_sample_t.htm); the data and settings above come from the run.
# data: bp
# settings: mu = population-mean, confidence = gamma
# hand-edited: the confidence level and the data come from the run, as the header says

# Single sample t test: the StatsDirect help example (resting systolic blood
# pressure of 20 first year resident doctors) in R
bp <- bp[!is.na(bp)]
if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95
pct <- paste0(100 * confidence, "%")
n <- length(bp)

# Figures to 6 decimal places, with * for one that cannot be given
six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))

# R's standard test gives t, df, the two sided P and a 95% confidence interval for
# the mean. StatsDirect's interval is for the difference between the sample and
# population means, so its limits are these less 120.
if (min(bp) < max(bp)) {
  r <- t.test(bp, mu = mu, conf.level = confidence)
  print(r)
} else {   # t.test stops when all the values are the same: the interval then has no width
  t <- (mean(bp) - mu) / 0
  cat("t =", six(t), " df =", n - 1, " P =", if (is.nan(t)) "*" else 0, "\n")
  r <- list(p.value = if (is.nan(t)) NA else 0, conf.int = rep(mean(bp), 2))
}

# The report's other lines, to 6 decimal places
cat("Sample mean =", six(mean(bp)), "  Sample size n =", n,
    "  Sample sd =", six(sd(bp)), "\n")
cat(pct, "confidence interval for mean difference =", six(r$conf.int[1] - mu), "to",
    six(r$conf.int[2] - mu), "\n")
cat("One sided P =", if (is.na(r$p.value)) "*" else sprintf("%.4f", r$p.value / 2), "\n")

# Power at the selected significance level to detect the difference and sd seen,
# from the noncentral t distribution; strict = TRUE counts rejections in both
# tails, as StatsDirect does.
alpha <- 1 - confidence
power <- if (min(bp) == max(bp)) NA else
  power.t.test(n = n, delta = mean(bp) - mu, sd = sd(bp), sig.level = alpha,
               type = "one.sample", strict = TRUE)$power
power_shown <- if (is.na(power)) "*" else if (power > 0.9999) "> 99.99%" else if (power < 0.0001) "< 0.01%" else sprintf("= %.2f%%", 100 * power)
cat(sprintf("Power (for %g%% significance)", 100 * alpha), power_shown, "\n")
