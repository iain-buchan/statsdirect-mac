# StatsDirect recipe: 2 by 2 chi-square test with and without the continuity correction, as the help shows it in R.
# From the help's R code (chi_square_tests/22.htm); the data and settings above come from the run.
# table: counts
# settings: confidence = cco, study = study_type, fisher = doFisher
# hand-edited: the confidence level and the data come from the run, as the header says

if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95

# 2 by 2 chi-square test: the StatsDirect help example (Armitage and Berry 1994, deaths
# among 257 patients given treatment A and 244 given treatment B) in R
pct <- paste0(100 * confidence, "%")
print(addmargins(counts))
n <- sum(counts)

# R's standard test: chisq.test applies Yates' continuity correction to a 2 by 2
# table by default and leaves it out when correct = FALSE. The expected values are
# the row total times the column total divided by n.
uncorrected <- chisq.test(counts, correct = FALSE)
yates <- chisq.test(counts, correct = TRUE)
print(uncorrected)
print(yates)

six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
pv <- function(p) {
  if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
x2 <- unname(uncorrected$statistic)
cat("Expected values:", six(t(uncorrected$expected)), "\n")
cat("Uncorrected Chi-square =", six(x2), " ", pv(uncorrected$p.value), "\n")
cat("Yates-corrected Chi-square =", six(unname(yates$statistic)), " ",
    pv(yates$p.value), "\n")

# Measures of association: Pearson's coefficient of contingency, and Cramer's V
# carrying the sign of ad - bc (negative here: fewer deaths with A than expected)
a <- counts[1, 1]
b <- counts[1, 2]
c <- counts[2, 1]
d <- counts[2, 2]
margins <- prod(rowSums(counts), colSums(counts))
cat("Pearson's contingency =", six(sqrt(x2 / (x2 + n))), "\n")
cat("Cramer's V (signed) =", six((a * d - b * c) / sqrt(margins)), "\n")

# Odds ratio analysis (a case-control study): the sample odds ratio ad/bc with
# Woolf's (logit) interval from the standard error of its logarithm
if (study == "casecontrol") {   # the odds ratio of a case-control study
or <- a * d / (b * c)
z <- qnorm((1 + confidence) / 2)
se <- sqrt(1 / a + 1 / b + 1 / c + 1 / d)
cat("Odds Ratio =", six(or), "\n")
cat("Approximate", pct, "confidence interval =", six(exp(log(or) - z * se)), "to",
    six(exp(log(or) + z * se)), "\n")
}
if (study == "cohort" && b == 0) {
  cat("The risk ratio is not given: none of those without the characteristic has the outcome.\n")
} else if (study == "cohort") {   # the relative risk of a cohort study, with the score limits of Koopman
n1 <- a + c
n2 <- b + d
p1 <- a / n1
p0 <- b / n2
rr <- p1 / p0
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
kl <- koopman(a, n1, b, n2, confidence)
cat("Relative risk =", six(rr), "\n")
cat("Approximate (Koopman)", pct, "confidence interval =", six(kl[1]), "to", six(kl[2]), "\n")

# As in the prospective risk report, invert the continuity-corrected sample-size
# formula for power. Use the uncorrected normal power if no root is bracketed.
alpha <- 1 - confidence
m <- n2 / n1
z <- qnorm(1 - alpha / 2)
pbar <- (p1 + m * p0) / (m + 1)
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

# Miettinen and Nurminen score limits: estimate both risks under the constraint
# that they differ by delta, using the variance correction N / (N - 1).
risk_difference <- p1 - p0
miettinen_score <- function(delta) {
  if (delta == risk_difference) return(-qchisq(confidence, 1))
  loglik <- function(q0) {
    q1 <- q0 + delta
    part <- function(x, p) if (x == 0) 0 else x * log(p)
    part(a, q1) + part(n1 - a, 1 - q1) + part(b, q0) + part(n2 - b, 1 - q0)
  }
  q0 <- optimize(loglik, c(max(0, -delta), min(1, 1 - delta)), maximum = TRUE,
                 tol = 1e-12)$maximum
  q1 <- q0 + delta
  (risk_difference - delta)^2 /
    ((q1 * (1 - q1) / n1 + q0 * (1 - q0) / n2) * n / (n - 1)) - qchisq(confidence, 1)
}
risk_limits <- c(   # a difference of -1 or 1 is its own limit
  if (risk_difference <= -1 + 1e-9) -1 else uniroot(miettinen_score, c(-1 + 1e-9, risk_difference), tol = 1e-12)$root,
  if (risk_difference >= 1 - 1e-9) 1 else uniroot(miettinen_score, c(risk_difference, 1 - 1e-9), tol = 1e-12)$root)
cat("Risk difference =", six(risk_difference), "\n")
cat("Approximate (Miettinen)", pct, "confidence interval =", six(risk_limits[1]), "to",
    six(risk_limits[2]), "\n")

# Population attributable risk, given when the relative risk is above 1: the population
# proportion exposed is taken from the cohort, and the variance is Walter's (1978)
if (rr > 1) {
  px <- n1 / n
  par <- px * (rr - 1) / (1 + px * (rr - 1))
  se_par <- sqrt(b * n * (a * d * (n - b) + b^2 * c) / ((a + b)^3 * n2^3))
  cat("Population exposure % =", six(100 * px), "\n")
  cat("Population attributable risk % =", six(100 * par), "\n")
  cat("Approximate (Walter)", pct, "confidence interval =", six(100 * (par - z * se_par)), "to",
      six(100 * (par + z * se_par)), "\n")
}
}

# fisher.test: its P value is the two sided P by summation of the tables no more
# probable than the one observed. The one sided P is that of the tail that the count is
# in: alternative = "less" for a count below its expectation (41 or fewer deaths with A)
# and "greater" for a count above it. Its interval is the exact conditional
# one, agreeing with the report to four decimal places, and its estimate is the
# conditional maximum likelihood odds ratio rather than the sample odds ratio above.
if (isTRUE(fisher) || study == "casecontrol") {   # always with the odds ratio, otherwise when the run asked for it
if (any(counts != round(counts))) {   # the exact tests take whole numbers
  counts <- round(counts)
  print(addmargins(counts))
  print(outer(rowSums(counts), colSums(counts)) / sum(counts))   # the expected counts
}
a <- counts[1, 1]
b <- counts[1, 2]
c <- counts[2, 1]
d <- counts[2, 2]
n <- sum(counts)
print(fisher.test(counts, conf.level = confidence))
tail <- if (a > (a + b) * (a + c) / n) "greater" else "less"
one_sided <- fisher.test(counts, alternative = tail)$p.value
cat("Exact Fisher one sided ", pv(one_sided),
    ", two sided ", pv(fisher.test(counts)$p.value), "\n", sep = "")
if (study != "casecontrol") {   # twice the one sided P, and the mid-P: half the probability of the observed table is left out
  half <- dhyper(a, a + c, b + d, a + b) / 2
  cat("Doubled one sided ", pv(min(1, 2 * one_sided)), "\n", sep = "")
  cat("Exact mid-P one sided ", pv(one_sided - half), ", two sided ", pv(min(1, 2 * (one_sided - half))), "\n", sep = "")
}
}

# The exact limits to six places, and the mid-P versions: with the margins fixed,
# a has the hypergeometric distribution weighted by psi^a at odds ratio psi. A limit
# is the psi at which one tail is 2.5%, counting the probability of the observed a
# in full (Fisher) or by half (mid-P). The one sided P is the smaller tail at psi = 1
# and the two sided mid-P is twice it.
if (study == "casecontrol") {   # the exact limits of the odds ratio
k <- max(0, a + b - (b + d)):min(a + b, a + c)     # the possible values of a
pr <- function(psi) {
  lw <- dhyper(k, a + c, b + d, a + b, log = TRUE) + k * log(psi)   # on the log scale
  w <- exp(lw - max(lw))
  w / sum(w)
}
lower <- function(psi, w) sum(pr(psi)[k < a]) + w * pr(psi)[k == a]
upper <- function(psi, w) sum(pr(psi)[k > a]) + w * pr(psi)[k == a]
search <- function(tail, w) {   # on the log scale
  exp(uniroot(function(l) tail(exp(l), w) - (1 - confidence) / 2, c(-30, 30), tol = 1e-12)$root)
}
from <- function(w) if (a == min(k)) 0 else search(upper, w)    # a is the least that it can be
to <- function(w) if (a == max(k)) Inf else search(lower, w)    # a is the greatest that it can be
cat("Fisher exact", pct, "confidence interval =", six(from(1)), "to", six(to(1)), "\n")
cat("mid-P exact", pct, "confidence interval =", six(from(0.5)), "to", six(to(0.5)), "\n")
mid <- min(lower(1, 0.5), upper(1, 0.5))
cat("Exact mid-P one sided ", pv(mid), ", two sided ", pv(min(1, 2 * mid)), "\n",
    sep = "")
}
