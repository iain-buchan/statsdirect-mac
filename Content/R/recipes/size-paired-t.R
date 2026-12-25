# StatsDirect recipe: Sample size for a paired or single sample t test, as the help shows it in R.
# From the help's R code (sample_size/paired_t_test.htm); the data and settings above come from the run.
# settings: delta = d, sdiff = sd, target = p, alpha = a

# Sample size for a paired t test: the StatsDirect help example (an invented plan for
# a study of peak expiratory flow rate before and after a cold walk, like the paired t
# test example: a fall of 20 L/min to detect, sd of paired differences 35 L/min) in R

# power.t.test solves for the number of pairs at which the power of the two sided
# paired t test, from the non-central t distribution, equals the target. strict = TRUE
# counts rejections in both tails as the report does; the default counts only the tail
# on the side of delta, which seldom changes the whole number of pairs.
# A difference below a ten thousandth of the standard deviation needs more pairs than the
# report can display: it gives, with a warning, the number for that ratio.
tiny <- abs(delta) / sdiff < 0.0001
if (!tiny && target > alpha) print(power.t.test(delta = delta, sd = sdiff, sig.level = alpha, power = target,
                              type = "paired", strict = TRUE))

# The smallest number of pairs whose power reaches the target: the two sided power with n
# pairs is from the non-central t distribution with n - 1 degrees of freedom and
# non-centrality delta / (sd / sqrt(n)). Search whole sizes up to the report limit.
six <- function(x) formatC(x, digits = 6, format = "f", drop0trailing = TRUE)
ratio <- max(abs(delta) / sdiff, 0.0001)
pw <- function(n) {
  tcrit <- qt(alpha / 2, n - 1, lower.tail = FALSE)
  pt(tcrit, n - 1, ratio * sqrt(n), lower.tail = FALSE) + pt(-tcrit, n - 1, ratio * sqrt(n))
}
low <- 1
n <- .Machine$integer.max
capped <- pw(n) < target
while (!capped && n - low > 1) {
  mid <- floor((low + n) / 2)
  if (pw(mid) >= target) n <- mid else low <- mid
}
if (capped) cat("The required number of pairs exceeds the report limit. The limit is shown below.\n")
cat("Alpha =", alpha, "\n")
cat("Power =", target, "\n")
cat("Difference of mean from zero =", delta, "\n")
cat("Standard deviation =", sdiff, "\n")
cat("Estimated minimum sample size =", six(n), "pairs\n")
cat("Degrees of freedom =", six(n - 1), "\n")
if (tiny && !capped) cat("(the number needed is greater than this: it is for a difference of", six(ratio * sdiff), ")\n")
cat("Power with", six(n), "pairs =", six(pw(n)), if (n > 2) paste("and with", six(n - 1), "pairs =", six(pw(n - 1))), "\n")
