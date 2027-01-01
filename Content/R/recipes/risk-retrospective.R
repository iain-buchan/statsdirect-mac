# StatsDirect recipe: Risk in a retrospective study (2 by 2), as the help shows it in R.
# From the help's R code (clinical_epidemiology/risk_retrospective.htm); the data and settings above come from the run.
# table: counts
# settings: confidence = cco, px = pe

# whole numbers, as in the report
counts <- round(counts)

if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95

# Risk (retrospective): the StatsDirect help example (Sahai and Khurshid 1996, heavy
# smoking of 16 or more cigarettes a day among 304 oral cancer cases and 139 controls)
# in R
pct <- paste0(100 * confidence, "%")
print(counts)
a <- counts[1, 1]   # cases with the factor
b <- counts[1, 2]   # cases without it
c <- counts[2, 1]   # controls with the factor
d <- counts[2, 2]   # controls without it

# R's standard test conditions on both margins of the table. Its odds ratio is the
# conditional maximum likelihood estimate and its interval is the exact Fisher
# interval: each limit leaves 2.5% in one tail of the conditional distribution. Its
# P value is the two sided Fisher P. All three are found to about four significant
# figures, so the last digits differ from the report, which is exact to 6 places.
print(fisher.test(counts, conf.level = confidence))

six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
pv <- function(p) {
  if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
odds <- a * d / (b * c)
cat("Observed odds ratio =", six(odds), "\n")

# Approximate power: the power with which Fisher's exact test on samples of this size
# (348 with the factor, 95 without) would detect the observed difference between the
# proportions of cases, a / (a + c) and b / (b + d), at the two sided 5% level. It is
# the power at which the continuity corrected sample size formula of Casagrande, Pike
# and Smith (1978), in the form given by Fleiss, returns the size of the exposed group.
alpha <- 1 - confidence
n1 <- a + c                               # factor present
n0 <- b + d                               # factor absent
p1 <- a / n1
p0 <- b / n0
m <- n0 / n1                              # unexposed per exposed subject
z <- qnorm(1 - alpha / 2)
pbar <- (p1 + m * p0) / (m + 1)
# If no root is bracketed, as when the power is all but certain, the normal power without the
# correction is given.
null_sd <- sqrt((1 + 1 / m) * pbar * (1 - pbar))
alt_sd <- sqrt(p0 * (1 - p0) / m + p1 * (1 - p1))
shift <- sqrt(n1) * (p0 - p1)
power <- pnorm((-z * null_sd - shift) / alt_sd) +
  pnorm((z * null_sd - shift) / alt_sd, lower.tail = FALSE)
if (is.finite(power) && p0 != p1 && power > alpha) {
  size_error <- function(power) {
    np <- ((z * null_sd + qnorm(power) * alt_sd) / (p0 - p1))^2
    (sqrt(np) + sqrt(np + 2 * (m + 1) / (m * abs(p0 - p1))))^2 / 4 - n1
  }
  bracket <- c(alpha, min(power, 1 - 1e-12))
  if (prod(vapply(bracket, size_error, numeric(1))) < 0)
    power <- uniroot(size_error, bracket, tol = 1e-10)$root
}
power_shown <- if (is.na(power)) "*" else if (power > 0.9999) "> 99.99%" else if (power < 0.0001) "< 0.01%" else
  paste0("= ", formatC(100 * power, digits = 2, format = "f", drop0trailing = TRUE), "%")
cat("Approximate power (for ", 100 * alpha, "% significance) ", power_shown, "\n", sep = "")

# Woolf's (logit) interval from the standard error of the log odds ratio, which needs four
# counts above zero
se <- sqrt(1 / a + 1 / b + 1 / c + 1 / d)
if (all(counts > 0))
  cat("Approximate (Woolf, logit)", pct, "confidence interval =",
      six(exp(log(odds) - z * se)), "to", six(exp(log(odds) + z * se)), "\n")

# The conditional estimate and exact limits to full precision. Given the margins, the
# top left cell a can take the values lo to hi, with probabilities proportional to the
# central hypergeometric probabilities times (odds ratio)^a
m1 <- a + b                    # cases
lo <- max(0, m1 - n0)
hi <- min(m1, n1)
x <- lo:hi
prob <- function(psi) {        # the distribution of a when the odds ratio is psi
  lw <- dhyper(x, n1, n0, m1, log = TRUE) + (x - lo) * log(psi)
  w <- exp(lw - max(lw))
  w / sum(w)
}
cat("Conditional maximum likelihood estimates:\n")
# The estimate makes the expected value of a equal to the observed a. It is 0 when a is the
# least that it can be, and infinite when a is the greatest.
cmle <- if (a == lo) 0 else if (a == hi) Inf else
  exp(uniroot(function(l) sum(x * prob(exp(l))) - a, c(-30, 30), tol = 1e-12)$root)
cat("Conditional estimate of odds ratio =", six(cmle), "\n")

# Exact Fisher limits: the lower limit is the odds ratio under which a or more is
# a 2.5% upper tail, the upper limit the one under which a or fewer is a 2.5% lower
# tail. The mid-P limits count half of the probability of a itself in each tail.
limit <- function(upper, half) {
  if (!upper && a == lo) return(0)
  if (upper && a == hi) return(Inf)
  tail <- function(l) {
    p <- prob(exp(l))
    if (upper) sum(p[x < a]) + half * p[x == a] else sum(p[x > a]) + half * p[x == a]
  }
  exp(uniroot(function(l) tail(l) - alpha / 2, c(-30, 30), tol = 1e-12)$root)
}
cat("Exact Fisher", pct, "confidence interval =", six(limit(FALSE, 1)), "to",
    six(limit(TRUE, 1)), "\n")

# P values at an odds ratio of 1. The one sided Fisher P is the smaller tail; the two
# sided Fisher P adds up the tables no more probable than the observed one, as
# fisher.test does, allowing a tiny tolerance for probabilities that are equal in
# theory but differ by rounding.
p_null <- prob(1)
up <- sum(p_null[x >= a])
down <- sum(p_null[x <= a])
cat("Exact Fisher one sided ", pv(min(up, down)), ", two sided ",
    pv(sum(p_null[p_null <= p_null[x == a] * (1 + 1e-7)])), "\n", sep = "")

# The mid-P versions count half of the probability of the observed table, and the
# two sided mid-P is twice the one sided value
cat("Exact mid-P", pct, "confidence interval =", six(limit(FALSE, 0.5)), "to",
    six(limit(TRUE, 0.5)), "\n")
mid <- min(up, down) - 0.5 * p_null[x == a]
cat("Exact mid-P one sided ", pv(mid), ", two sided ", pv(min(2 * mid, 1)), "\n",
    sep = "")

# Population attributable risk, reported when the odds ratio exceeds 1. With no
# population figure entered, the exposure is estimated from the controls, c / (c + d),
# and the attributable fraction Px (OR - 1) / (1 + Px (OR - 1)) is then the same as
# 1 - (b / (a + b)) / (d / (c + d)), whose large sample variance is Walter's (1978).
# All three are printed as percentages.
if (is.finite(odds) && odds > 1) {
  if (is.null(px) || !is.finite(px) || px < 0 || px > 1) {
    px <- c / (c + d)
    par <- px * (odds - 1) / (1 + px * (odds - 1))
    var_par <- (b * (c + d) / (d * (a + b)))^2 * (a / (b * (a + b)) + c / (d * (c + d)))
    par_ci <- par + c(-1, 1) * z * sqrt(var_par)
    exposure_note <- "(exposure among the controls)"
  } else {
    # An entered exposure is fixed: carry the Woolf odds-ratio limits through the PAR formula.
    attributable <- function(or) px * (or - 1) / (1 + px * (or - 1))
    par <- attributable(odds)
    par_ci <- attributable(exp(log(odds) + c(-1, 1) * z * se))
    exposure_note <- "(as entered)"
  }
  cat("Population exposure % =", six(100 * px), exposure_note, "\n")
  cat("Population attributable risk % =", six(100 * par), "\n")
  cat("Approximate", pct, "confidence interval =", six(100 * par_ci[1]), "to",
      six(100 * par_ci[2]), "\n")
}
