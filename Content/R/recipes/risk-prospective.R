# StatsDirect recipe: Risk in a prospective study (2 by 2), as the help shows it in R.
# From the help's R code (clinical_epidemiology/risk_prospective.htm); the data and settings above come from the run.
# table: counts
# settings: confidence = cco, pe = pe

# whole numbers, as in the report
counts <- round(counts)

if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95

# Risk (prospective): the StatsDirect help example (Sahai and Khurshid 1996, coronary
# heart disease after six years in 1329 Framingham men aged 40 to 59, by serum
# cholesterol at the start) in R
pct <- paste0(100 * confidence, "%")
print(addmargins(counts))
a <- counts[1, 1]   # exposed with the outcome
b <- counts[1, 2]   # unexposed with the outcome
c <- counts[2, 1]   # exposed without it
d <- counts[2, 2]   # unexposed without it
n1 <- a + c         # exposed
n2 <- b + d         # unexposed
m1 <- a + b         # with the outcome
n <- n1 + n2

# R's standard test compares the two outcome rates, 72 of 756 and 20 of 573, with
# a chi-square test (uncorrected here). The two rates it prints are the risks in the
# exposed and the unexposed, but its interval for their difference is the simple
# normal (Wald) one, not the Miettinen and Nurminen interval of the report
print(prop.test(t(counts), correct = FALSE, conf.level = confidence))

six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
p1 <- a / n1
p0 <- b / n2
rr <- p1 / p0
cat("Risk ratio (relative risk in incidence study) =", six(rr), "\n")

# Base R has no function for the confidence interval of a ratio of two binomial
# proportions, so the limits are found as Koopman (1984) defines them: the ratios at
# which the score chi-square, with the two rates estimated under the constraint that
# they have that ratio, reaches the selected confidence critical value. With no exposed
# subject with the outcome the lower limit is 0; with no unexposed one the upper is infinite.
koopman <- function(x1, n1, x0, n0, level) {
  z <- qnorm((1 + level) / 2)
  if (x1 == n1 && x0 == n0) return(c(n1 / (n1 + z^2), (n0 + z^2) / n0))   # everybody in both groups
  score <- function(theta) {
    A <- (n0 + n1) * theta
    B <- (x0 + n1) * theta + x1 + n0
    # the constrained estimate of the second proportion; neither proportion can be above 1
    p0 <- min(2 * (x0 + x1) / (B + sqrt(max(0, B^2 - 4 * A * (x0 + x1)))), 1, 1 / theta)
    p1 <- theta * p0
    (x1 / n1 - theta * x0 / n0) / sqrt(p1 * (1 - p1) / n1 + theta^2 * p0 * (1 - p0) / n0)
  }
  limit <- function(target) exp(uniroot(function(l) score(exp(l)) - target, c(-60, 60), tol = 1e-12)$root)
  c(if (x1 == 0) 0 else limit(z), if (x0 == 0) Inf else limit(-z))
}
k <- koopman(a, n1, b, n2, level = confidence)
cat("Approximate (Koopman)", pct, "confidence interval =", six(k[1]), "to", six(k[2]),
    "\n")

# Approximate power: the power with which Fisher's exact test on groups of this size
# (756 exposed, 573 unexposed) would detect the observed difference between the two
# rates at the selected two sided significance level. It is the power at which the
# continuity corrected sample size formula of Casagrande, Pike and Smith (1978), in the form given by
# Fleiss, returns the size of the exposed group.
alpha <- 1 - confidence
m <- n2 / n1                              # unexposed per exposed subject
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

# The risk difference, with the score interval of Miettinen and Nurminen (1985): the
# differences at which the chi-square, with the two rates estimated by maximum
# likelihood under the constraint that they differ by that amount, reaches the
# selected confidence critical value. The variance carries their factor of N / (N - 1).
cat("Risk difference =", six(p1 - p0), "\n")
miettinen <- function(x1, n1, x0, n0, level) {
  dhat <- x1 / n1 - x0 / n0
  chi2 <- function(delta) {
    if (delta == dhat) return(0)
    loglik <- function(q0) {
      q1 <- q0 + delta
      x1 * log(q1) + (n1 - x1) * log(1 - q1) + x0 * log(q0) + (n0 - x0) * log(1 - q0)
    }
    q0 <- optimize(loglik, c(max(0, -delta), min(1, 1 - delta)), maximum = TRUE,
                   tol = 1e-12)$maximum
    q1 <- q0 + delta
    (dhat - delta)^2 /
      ((q1 * (1 - q1) / n1 + q0 * (1 - q0) / n0) * (n1 + n0) / (n1 + n0 - 1))
  }
  f <- function(delta) chi2(delta) - qchisq(level, 1)
  lower <- if (dhat <= -1 + 1e-9) -1 else uniroot(f, c(-1 + 1e-9, dhat), tol = 1e-12)$root
  upper <- if (dhat >= 1 - 1e-9) 1 else uniroot(f, c(dhat, 1 - 1e-9), tol = 1e-12)$root
  c(lower, upper)
}
mn <- miettinen(a, n1, b, n2, level = confidence)
cat("Approximate (Miettinen)", pct, "confidence interval =", six(mn[1]), "to", six(mn[2]),
    "\n")

# Population attributable risk, reported when the relative risk exceeds 1. With no
# population figure entered, the proportion exposed is estimated from the cohort as
# (a + c) / n, and the attributable fraction Px (RR - 1) / (1 + Px (RR - 1)) is then
# the same as 1 - (b / (b + d)) / ((a + b) / n): the share of the overall incidence
# that would go if the whole cohort had the rate of the unexposed. Its large sample
# variance is Walter's (1978). A population figure that was entered is fixed: the limits of the
# risk ratio are then carried through the formula. All three are printed as percentages.
if (is.finite(rr) && rr > 1) {
  entered <- !is.null(pe) && is.finite(pe) && pe >= 0 && pe <= 1
  px <- if (entered) pe else n1 / n   # the population proportion exposed when one was given
  attributable <- function(ratio) px * (ratio - 1) / (1 + px * (ratio - 1))
  par <- attributable(rr)
  var_par <- b * n * (a * d * (n - b) + b^2 * c) / (m1^3 * n2^3)
  par_ci <- if (entered) attributable(k) else par + c(-1, 1) * z * sqrt(var_par)
  cat("Population exposure % =", six(100 * px), if (entered) "(as entered)", "\n")
  cat("Population attributable risk % =", six(100 * par), "\n")
  cat("Approximate", if (entered) "(from the Koopman limits of the risk ratio)" else "(Walter)", pct,
      "confidence interval =", six(100 * par_ci[1]), "to", six(100 * par_ci[2]), "\n")
}
