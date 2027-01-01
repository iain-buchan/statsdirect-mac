# StatsDirect recipe: weighted descriptive summaries of every selected column.
# From the help's R code (basic_descriptive_statistics/univariate_summary.htm); the data and settings above come from the run.
# data: samples... = data, weight = weights
# settings: confidence = gamma, centile_a = report-udca, centile_b = report-udcb, show_n = report-valid-data, show_missing = report-missing-data, show_sum = report-sum, show_mean = report-mean, show_variance = report-variance, show_sd = report-sd, show_cv = report-variance-coeff, show_se = report-sem, show_upper = report-u95cl, show_lower = report-l95cl, show_geometric = report-geometric-mean, show_skewness = report-skewness, show_kurtosis = report-kurtosis, show_max = report-maximum, show_uq = report-uq, show_median = report-median, show_lq = report-lq, show_iqr = report-iqr, show_min = report-minimum, show_range = report-range, show_centiles = report-udc
# hand-edited: every selected column and the choices for the report; a confidence level of 0% or 100% is taken as 95%, as the report takes it

# StatsDirect first scales the weights to sum to the number of values n, then
# uses n - 1 for the variance and n for the moments and the standard error, so a
# weighted summary is not the summary of the values repeated by their weights.
if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95
if (is.null(centile_a)) centile_a <- 0.05
if (is.null(centile_b)) centile_b <- 0.95
if (any(weight < 0, na.rm = TRUE)) stop("weights must not be negative")
six <- function(x) ifelse(is.na(x), "*", formatC(round(x, 6) + 0, digits = 6, format = "f", drop0trailing = TRUE))
# The first ordered value at which the cumulative scaled weight exceeds pn, or the
# average of it and the value before if the cumulative weight reaches pn exactly
centile <- function(p) {
  if (p < 0 || p > 1) return(NA_real_)
  if (p == 0) return(value[1])
  if (p == 1) return(value[n])
  cum <- cumsum(w)
  i <- min(which(cum > p * n + 1e-9 * n), n)
  if (i > 1 && abs(cum[i - 1] - p * n) <= 1e-9 * n) (value[i - 1] + value[i]) / 2 else value[i]
}
summary_shown <- vapply(list(show_n, show_missing, show_sum, show_mean, show_variance, show_sd,
  show_cv, show_se, show_upper, show_lower, show_geometric, show_skewness, show_kurtosis,
  show_max, show_uq, show_median, show_lq, show_iqr, show_min, show_range, show_centiles, show_centiles),
  function(choice) is.null(choice) || isTRUE(choice), logical(1))
summary_labels <- c("Valid data", "Missing data", "Sum of weights", "Mean", "Variance", "Standard deviation",
  "Variance coefficient", "Standard error of mean", paste0("Upper ", 100 * confidence, "% CL of mean"),
  paste0("Lower ", 100 * confidence, "% CL of mean"), "Geometric mean", "Skewness", "Kurtosis", "Maximum",
  "Upper quartile", "Median", "Lower quartile", "Interquartile range", "Minimum", "Range",
  paste("Centile", 100 * centile_b), paste("Centile", 100 * centile_a))
summary_results <- list()
for (column in seq_along(samples)) {
  value <- samples[[column]]
  w <- weight[seq_along(value)]
  used <- !is.na(w) & w > 0   # a row without a weight is in no variable
  missing_values <- sum(used & is.na(value))
  used <- used & !is.na(value)
  ordered <- order(value[used])
  value <- value[used][ordered]
  w <- w[used][ordered]
  n <- length(value)
  result <- c(n = n, missing = missing_values, sum = sum(w), mean = NA, variance = NA, sd = NA, cv = NA,
    se = NA, upper = NA, lower = NA, geometric = NA, skewness = NA, kurtosis = NA, maximum = NA, uq = NA,
    median = NA, lq = NA, iqr = NA, minimum = NA, range = NA, centile_b = NA, centile_a = NA)
  w <- w * n / sum(w)
  if (n > 0) {
    m <- sum(w * value) / n
    m <- m + sum(w * (value - m)) / n   # less what the rounding of the first sum has left
    result["mean"] <- m
    if (all(value > 0)) result["geometric"] <- exp(sum(w * log(value)) / n)
    result[c("maximum", "uq", "median", "lq", "minimum", "centile_b", "centile_a")] <-
      vapply(c(1, 0.75, 0.5, 0.25, 0, centile_b, centile_a), centile, double(1))
    result[c("iqr", "range")] <- c(result["uq"] - result["lq"], value[n] - value[1])
  }
  if (n > 1) {
    v <- if (value[1] == value[n]) 0 else sum(w * (value - m)^2) / (n - 1)
    result[c("variance", "sd", "se")] <- c(v, sqrt(v), sqrt(v / n))
    if (m != 0) result["cv"] <- sqrt(v) / m
    result[c("lower", "upper")] <- m + c(-1, 1) * qt((1 + confidence) / 2, n - 1) * sqrt(v / n)
    if (n > 3 && v > 0) {
      mom <- function(k) sum(w * (value - m)^k) / n
      result[c("skewness", "kurtosis")] <- c(mom(3) / mom(2)^1.5, mom(4) / mom(2)^2)
    }
  }
  summary_results[[column]] <- result
}
# As in the report: a row for each statistic and a column for each variable
summary_table <- vapply(summary_results, six, character(length(summary_labels)))
dimnames(summary_table) <- list(summary_labels, names(samples))
print(summary_table[summary_shown, , drop = FALSE], quote = FALSE, right = TRUE)
