# StatsDirect recipe: Likelihood ratios of a test with several levels, as the help shows them in R.
# From the help's R code (clinical_epidemiology/likelihood_ratios.htm); the data and settings above come from the run.
# data: mi = data, no_mi = data
# settings: confidence = z1

ck <- paste("Level", LETTERS[seq_along(mi)])   # the rows of the grid typed in have no labels
# Likelihood ratios for the levels of a test: the StatsDirect help example (Sackett et
# al. 1991, p. 111, initial creatine kinase levels of 230 patients who had an acute
# myocardial infarction and 130 who had not, in four ranges of CK) in R
pct <- paste0(100 * confidence, "%")
counts <- cbind(MI = mi, "No MI" = no_mi)
rownames(counts) <- ck
print(addmargins(counts))

# The likelihood ratio of a level is the proportion of the MI patients at that level
# over the proportion of the non-MI patients there; the proportions come from
# prop.table applied down the columns
p <- prop.table(counts, margin = 2)
print(p, digits = 4)
lr <- p[, "MI"] / p[, "No MI"]
print(lr, digits = 7)

# Base R has no function for the confidence interval of a ratio of two binomial
# proportions, so the limits are found as Koopman (1984) defines them: the ratios at
# which the score chi-square, with the two proportions estimated under the constraint
# that they have that ratio, reaches the critical value for the selected confidence
# level. With a count of zero a limit is 0 or infinite.
koopman <- function(x1, n1, x0, n0, level) {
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

# The report's table: one row per level, numbered in the order given
six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
cat("Result  + Feature  - Feature  Likelihood Ratio", pct, "CI (Koopman)\n")
for (i in seq_along(mi)) {
  k <- koopman(mi[i], sum(mi), no_mi[i], sum(no_mi), level = confidence)
  cat(i, " ", mi[i], " ", no_mi[i], " ", six(k[1]), " ", six(k[2]), " to ", six(k[3]),
      "\n", sep = "")
}

# Bayes' theorem in odds form: with a prior probability of MI of 0.5, say, the prior
# odds are 1, and a CK of 280 or more multiplies them by that level's likelihood ratio
prior <- 0.5
posterior_odds <- prior / (1 - prior) * lr[1]
cat("Posterior probability of MI given CK of 280 or more =",
    six(posterior_odds / (posterior_odds + 1)), "\n")
