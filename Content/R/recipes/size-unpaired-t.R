# StatsDirect recipe: Sample size for an unpaired t test, as the help shows it in R.
# From the help's R code (sample_size/unpaired_t_test.htm); the data and settings above come from the run.
# settings: delta = d, sd = sd, m = m, power = p, alpha = a

# Sample size for an unpaired t test: the StatsDirect help example (a planned trial
# of a treatment expected to lower systolic blood pressure by 5 mmHg, SD 12 mmHg,
# made up for the help) in R

# power.t.test solves the same two sided non-central t power equation as the report,
# but only for two groups of the same size (m = 1). Its n is per group and is not a
# whole number: the report gives the next whole number, the smallest n whose power
# reaches the target. strict = TRUE counts a rejection in either tail as power, as
# the report does; here the lower tail adds almost nothing.
# A difference below a ten thousandth of the standard deviation needs more subjects than the
# report can display: it gives, with a warning, the number for that ratio.
tiny <- abs(delta) / sd < 0.0001
if (m == 1 && !tiny) print(power.t.test(delta = delta, sd = sd, sig.level = alpha, power = power,
                   type = "two.sample", alternative = "two.sided", strict = TRUE))

# For m controls per experimental subject the controls are the next whole number to m n. The
# power with n experimental subjects comes from the non-central t distribution with
# n + controls - 2 degrees of freedom, and the report gives the smallest n whose power
# reaches the target. The search starts from the normal approximation.
six <- function(x) formatC(x, digits = 6, format = "f", drop0trailing = TRUE)
size_unpaired <- function(delta, sd, m, power, alpha) {
  stopifnot(m > 0)
  ratio <- max(abs(delta) / sd, 0.0001)
  controls <- function(n) ceiling(round(m * n, 9))
  power_of <- function(n) {
    df <- n + controls(n) - 2
    if (df < 1) return(0)
    ncp <- ratio / sqrt(1 / n + 1 / controls(n))
    tcrit <- qt(1 - alpha / 2, df)
    pt(tcrit, df, ncp, lower.tail = FALSE) + if (tiny) 0 else pt(-tcrit, df, ncp)
  }
  n <- max(2, ceiling((1 + 1 / m) * ((qnorm(1 - alpha / 2) + qnorm(power)) / ratio)^2))
  while (power_of(n) < power) n <- n + 1
  while (n > 2 && !tiny && power_of(n - 1) >= power) n <- n - 1
  cat("Alpha =", six(alpha), "\n")
  cat("Power =", six(power), "\n")
  cat("Difference between means =", six(delta), "\n")
  cat("Standard deviation =", six(sd), "\n")
  cat("Controls per experimental subject", six(m), "\n")
  cat("Estimated minimum sample size =", six(n), "experimental subjects and",
      six(controls(n)), "controls.\n")
  cat("Degrees of freedom =", six(n + controls(n) - 2), "\n")
  if (tiny) cat("(the number needed is greater than this: it is for a difference of", six(ratio * sd), ")\n")
  cat("Power at this sample size =", six(power_of(n)), "\n\n")
}
size_unpaired(delta, sd, m, power, alpha)
