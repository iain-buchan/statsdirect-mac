# StatsDirect recipe: Number needed to treat with its interval, as the help shows it in R.
# From the help's R code (clinical_epidemiology/nnt.htm); the data and settings above come from the run.
# settings: nc = nc, xc = xc, nt = nt, xt = xt, level = cco, brr = brr

# As in the report: whole numbers, and the larger number of each pair is the total
control <- sort(round(c(xc, nc)))
treated <- sort(round(c(xt, nt)))
xc <- control[1]
nc <- control[2]
xt <- treated[1]
nt <- treated[2]

# Number needed to treat: the StatsDirect help example (Haynes and Sackett 1993, a trial
# of an ACE inhibitor in severe congestive heart failure: 123 of 607 controls and 94 of
# 607 treated patients died within six months) in R

# Base R has no number needed to treat function. Each risk is a binomial proportion,
# and its exact (Clopper-Pearson) confidence interval is the one binom.test gives:
# the risk of death among the controls, for instance
print(binom.test(xc, nc, conf.level = level))

six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
risk <- function(x, n) {
  ci <- binom.test(x, n, conf.level = level)$conf.int
  paste0(x, "/", n, " = ", six(x / n), " (", six(ci[1]), " to ", six(ci[2]), ")")
}

# A relative risk is a ratio of two binomial proportions. Its interval is Koopman's
# (1984) score interval: the ratios at which the score chi-square, with the two
# proportions estimated under the constraint that they have that ratio, reaches the
# critical value. With a count of zero a limit is 0 or infinite.
koopman <- function(x1, n1, x0, n0) {   # the ratio (x1 / n1) / (x0 / n0)
  est <- (x1 / n1) / (x0 / n0)
  z <- qnorm((1 + level) / 2)
  if (x1 == n1 && x0 == n0) return(c(est, n1 / (n1 + z^2), (n0 + z^2) / n0))   # everybody in both groups
  score <- function(theta) {
    A <- (n0 + n1) * theta
    B <- (x0 + n1) * theta + x1 + n0
    # the constrained estimate of the second proportion; neither proportion can be above 1
    p0 <- min(2 * (x0 + x1) / (B + sqrt(max(0, B^2 - 4 * A * (x0 + x1)))), 1, 1 / theta)
    p1 <- theta * p0
    (x1 / n1 - theta * x0 / n0) / sqrt(p1 * (1 - p1) / n1 + theta^2 * p0 * (1 - p0) / n0)
  }
  limit <- function(target) exp(uniroot(function(l) score(exp(l)) - target, c(-60, 60), tol = 1e-12)$root)
  c(est, if (x1 == 0) 0 else limit(z), if (x0 == 0) Inf else limit(-z))
}
interval <- function(v) paste0(six(v[1]), " (", six(v[2]), " to ", six(v[3]), ")")
cat("Estimates with", paste0(100 * level, "%"), "confidence intervals:\n")
cat("Risk of event in controls =", risk(xc, nc), "\n")
cat("Risk of event in treated =", risk(xt, nt), "\n")
rre <- koopman(xt, nt, xc, nc)
cat("Relative risk of event =", interval(rre), "\n")
cat("Risk of no event in controls =", risk(nc - xc, nc), "\n")
cat("Risk of no event in treated =", risk(nt - xt, nt), "\n")
rrne <- koopman(nt - xt, nt, nc - xc, nc)
cat("Relative risk of no event =", interval(rrne), "\n")

# The odds ratio of death in the treated compared with the controls, with exact
# (Fisher) limits. fisher.test gives them to about four significant figures, around
# its conditional maximum likelihood estimate rather than the observed odds ratio
counts <- matrix(c(xt, nt - xt, xc, nc - xc), 2, byrow = TRUE,
                 dimnames = list(Group = c("Treated", "Controls"),
                                 Outcome = c("Died", "Survived")))
print(fisher.test(counts, conf.level = level))

# Solving the same equations reproduces the report's limits: given the margins of the
# table, the number of treated deaths follows the non-central hypergeometric
# distribution with the odds ratio as its parameter, and each limit puts a tail
# probability of 2.5% at the observed count
m1 <- xt + xc                            # deaths in all
x <- max(0, m1 - nc):min(m1, nt)         # the possible numbers of treated deaths
logd <- dhyper(x, nt, nc, m1, log = TRUE)
dens <- function(log_or) {
  w <- exp(logd + x * log_or - max(logd + x * log_or))
  w / sum(w)
}
solve_or <- function(f) exp(uniroot(f, c(-40, 40), tol = 1e-13)$root)
oor <- c(xt * (nc - xc) / (xc * (nt - xt)),
         if (xt == min(x)) 0 else solve_or(function(lo) sum(dens(lo)[x >= xt]) - (1 - level) / 2),
         if (xt == max(x)) Inf else solve_or(function(lo) sum(dens(lo)[x <= xt]) - (1 - level) / 2))
cat("Odds ratio of event in treated cf. controls =", interval(oor), "\n")

# The relative risk reduction is 1 - the relative risk of event, its limits likewise
rrr <- 1 - rre[c(1, 3, 2)]
cat("Relative risk reduction (controls-treated) =", interval(rrr), "\n")

# The risk difference, with the score interval of Miettinen and Nurminen (1985): the
# differences at which the score chi-square, with the two risks estimated by maximum
# likelihood under the constraint that they differ by that amount, and the variance
# multiplied by N / (N - 1), reaches the critical value. The constrained estimate of
# the treated risk is the root of the derivative of the log likelihood in it, or the end of its
# range if the derivative has no root there.
z <- qnorm(1 - (1 - level) / 2)
score <- function(d) {
  if (d == rd[1]) return(-z^2)
  dl <- function(p) {
    xc / (p + d) - (nc - xc) / (1 - p - d) + xt / p - (nt - xt) / (1 - p)
  }
  ends <- c(max(0, -d) + 1e-12, min(1, 1 - d) - 1e-12)
  p <- if (dl(ends[1]) <= 0) ends[1] else if (dl(ends[2]) >= 0) ends[2] else uniroot(dl, ends, tol = 1e-15)$root
  v <- ((p + d) * (1 - p - d) / nc + p * (1 - p) / nt) * (nc + nt) / (nc + nt - 1)
  (xc / nc - xt / nt - d)^2 / v - z^2
}
rd <- c(xc / nc - xt / nt, NA, NA)
rd[2] <- if (rd[1] <= -1 + 1e-9) -1 else uniroot(score, c(-1 + 1e-9, rd[1]), tol = 1e-14)$root
rd[3] <- if (rd[1] >= 1 - 1e-9) 1 else uniroot(score, c(rd[1], 1 - 1e-9), tol = 1e-14)$root
cat("Risk difference (controls-treated) =", interval(rd), "\n")

# The number needed to treat is 1 / the risk difference, and its limits are the
# reciprocals of the difference's limits. Altman (1998) quotes each as a number
# needed to treat for one patient to benefit (a positive difference) or to be harmed
# (a negative one), the harm limit first when the interval spans both. The rounded
# up figures are the whole numbers at or above them
nnt_text <- function(x, roundup = FALSE) {
  if (is.na(x)) return("*")
  paste0(if (roundup) ceiling(abs(x)) else six(abs(x)),
         if (x < 0) "_harm" else "_benefit")
}
nnt <- function(label, v) {
  l <- v[2:3]
  at <- ifelse(is.na(l), -Inf, l)
  l <- l[if (all(at < 0)) order(-at) else order(at)]
  cat("NNT [", label, "] = ", nnt_text(v[1]), " (", nnt_text(l[1]), " to ",
      nnt_text(l[2]), ")\n", sep = "")
  cat("NNT [", label, "] (rounded up) = ", nnt_text(v[1], TRUE), " (",
      nnt_text(l[1], TRUE), " to ", nnt_text(l[2], TRUE), ")\n", sep = "")
}
# 1 / 0 is infinite, and there is no number from a ratio that is infinite or not available
one_over <- function(x) ifelse(is.finite(x), ifelse(x == 0, Inf, 1 / x), NA)
nnt("risk difference", one_over(rd))

# Given an expected risk of the event without treatment at the optional prompt, the
# report adds the NNTs that assume the relative risk of event, the relative risk of no
# event or the odds ratio holds at that risk, by the formulae above: here 30%
if (!is.null(brr)) {   # the expected risk without treatment, when one was given
# 1 to 100 is taken as a percentage; the risk in the controls is used if it is not from 0 to 100
er <- if (brr >= 0 && brr < 1) brr else if (brr >= 1 && brr <= 100) brr / 100 else xc / nc
cat("Expected risk of event without treatment =", paste0(100 * er, "%"), "\n")
nnt("risk difference", one_over(rd))
nnt("relative risk of event", one_over(er * rrr))
nnt("relative risk of no event", one_over((1 - er) * (rrne - 1)))
nnt("odds ratio", (1 - er * (1 - oor)) * one_over((1 - er) * er * (1 - oor)))
}