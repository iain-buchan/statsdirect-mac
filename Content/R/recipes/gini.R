# StatsDirect recipe: Gini coefficient of inequality with bootstrap intervals, as the help shows it in R.
# From the help's R code (nonparametric_methods/gini.htm); the data and settings above come from the run.
# data: samples... = data, weights = weights
# settings: confidence = gamma, boots = boots, seed = seed
# hand-edited: every selected column, the native positive observations and jointly valid frequency weights

if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95
pct <- paste0(100 * confidence, "%")
six <- function(x) formatC(x, digits = 6, format = "f", drop0trailing = TRUE)

# The Gini coefficient from the values in ascending order (the argument i lets
# boot() below pass in a re-sample)
gini <- function(x, i = seq_along(x)) {
  x <- sort(x[i])
  n <- length(x)
  signif(sum((2 * seq_len(n) - n - 1) * x) / (n * sum(x)), 12)   # resamples with the coefficient of the data tie with it
}

# Bootstrap confidence intervals with the boot package, which comes with R: 2000
# re-samples as in the example (StatsDirect's default is 100,000). The limits
# depend on the random re-samples, so they differ a little from run to run and
# from StatsDirect's. R's bias is the mean re-sampled coefficient less G, the
# opposite way round to StatsDirect's. The BCa interval is given the jackknife
# influence values, so its acceleration is the one StatsDirect uses (Efron and
# Tibshirani 1993). With so few values R warns that the BCa limits are unstable.
if (!requireNamespace("boot", quietly = TRUE)) install.packages("boot", repos = "https://cloud.r-project.org")
library(boot)
set.seed(seed)

for (column in seq_along(samples)) {
  imr <- samples[[column]]
  keep <- if (is.null(weights)) !is.na(imr) & imr > 0 else
    complete.cases(imr, weights) & imr > 0
  imr <- imr[keep]
  if (!is.null(weights)) imr <- rep(imr, floor(weights[keep]))   # frequency weights: each value as many times as its weight, as the report takes them
  n <- length(imr)
  if (n < 2) stop("The Gini analysis needs at least two positive observations after applying the frequencies.")
  # The coefficient, coefficient of variation and Lorenz shares are dimensionless.
  magnitude <- floor(log2(max(imr)))
  if (abs(magnitude) > 400) imr <- imr / 2^min(1023, magnitude)

  G <- gini(imr)
  if (column > 1) cat("\n")
  cat("Analysis for ", names(samples)[column], ":\n", sep = "")
  cat("Positive non-zero observations =", n, "\n")
  cat("Variance coefficient =", six(sd(imr) / mean(imr)), "\n")
  cat("Gini coefficient =", six(G), "\n")
  cat("Unbiased estimator of population Gini coefficient =", six(G * n / (n - 1)), "\n")

  b <- eval(bquote(boot(imr, gini, R = .(boots))))
  cat("Re-samples =", b$R, "\n")
  print(b)
  if (all(imr == imr[1])) {
    cat("All observations are equal. Percentile limits are zero. The BCa interval is undefined.\n")
  } else {
    # With few re-samples the BCa adjustment may be infinite. Retain any
    # percentile interval and continue processing the remaining columns.
    ci <- tryCatch(boot.ci(b, conf = confidence, type = c("perc", "bca"), L = empinf(b, type = "jack")),
                   error = function(e) boot.ci(b, conf = confidence, type = "perc"))
    if (!is.null(ci)) print(ci)

    # StatsDirect multiplies the limits, like the coefficient, by n / (n - 1) for the
    # unbiased estimator
    if (is.null(ci$percent)) cat("Percentile interval unavailable from these re-samples.\n") else
      cat("Unbiased percentile", pct, "CI =", six(ci$percent[4] * n / (n - 1)), "to",
          six(ci$percent[5] * n / (n - 1)), "\n")
    if (is.null(ci$bca)) cat("BCa interval unavailable from these re-samples.\n") else
      cat("Unbiased BCa", pct, "CI =", six(ci$bca[4] * n / (n - 1)), "to",
          six(ci$bca[5] * n / (n - 1)), "\n")
  }

  # The Lorenz plot at the end of the report: the cumulative share of the variable
  # against the cumulative share of the sample (green), with the line of equality
  # (red)
  x <- sort(imr)
  plot(c(0, seq_len(n) / n), c(0, cumsum(x) / sum(x)), type = "b", col = "green",
       xlim = c(0, 1), ylim = c(0, 1), xlab = "Proportion of sample",
       ylab = "Proportion of variable", main = if (length(samples) > 1) names(samples)[column])
  abline(0, 1, col = "red")
}
