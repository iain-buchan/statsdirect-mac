# StatsDirect recipe: Diagnostic test of a 2 by 2 table, as the help shows it in R.
# From the help's R code (clinical_epidemiology/diagnostic.htm); the data and settings above come from the run.
# settings: tp = a, fp = b, fn = c, tn = d, confidence = cco

# whole numbers, as in the report
tp <- round(tp)
fp <- round(fp)
fn <- round(fn)
tn <- round(tn)

if (is.null(confidence) || !is.finite(confidence) || confidence <= 0 || confidence >= 1) confidence <- 0.95

# Diagnostic test 2 by 2 table: the StatsDirect help example (a hypothetical serum
# marker of disease, positive at 100 units or more: 431 diseased and 30 disease-free
# patients tested positive, 29 and 116 tested negative) in R
n <- tp + fp + fn + tn
counts <- matrix(c(tp, fp, fn, tn), 2, byrow = TRUE,
                 dimnames = list(Test = c("Positive", "Negative"),
                                 Disease = c("Present", "Absent")))
print(addmargins(counts))

# Each rate in the report is a binomial proportion with the exact (Clopper-Pearson)
# confidence interval that binom.test gives; the prevalence, for instance:
print(binom.test(tp + fn, n, conf.level = confidence))

# The report prints each rate as a proportion and as a percentage
six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
pc <- function(x) {
  ifelse(is.na(x), "*", paste0(formatC(100 * x, digits = 2, format = "f", drop0trailing = TRUE), "%"))
}
rate <- function(x, n) {
  ci <- if (n > 0) binom.test(x, n, conf.level = confidence)$conf.int else c(0, 1)   # a rate of nobody
  paste0(six(x / n), " (", six(ci[1]), " to ", six(ci[2]), "), ", pc(x / n), " (",
         pc(ci[1]), " to ", pc(ci[2]), ")")
}
prevalence <- (tp + fn) / n
cat("Prevalence (pre-test likelihood of disease)\n")
cat(rate(tp + fn, n), "\n")

# The change, in braces, is from the pre-test to the post-test likelihood: the
# difference of the two percentages
ppv <- tp / (tp + fp)
cat("Predictive value of +ve test (post-test likelihood of disease)\n")
cat(rate(tp, tp + fp), ", {change = ", pc(ppv - prevalence), "}\n", sep = "")
npv <- tn / (tn + fn)
cat("Predictive values of -ve test\n")
cat("(post-test likelihood of no disease)\n")
cat(rate(tn, tn + fn), ", {change = ", pc(npv - (fp + tn) / n), "}\n", sep = "")
# 1 - npv, whose exact interval is that of the false negatives among the test negatives
cat("(post-test disease likelihood despite -ve test)\n")
cat(rate(fn, tn + fn), ", {change = ", pc((1 - npv) - prevalence), "}\n", sep = "")
sens <- tp / (tp + fn)
cat("Sensitivity (true positive rate)\n")
cat(rate(tp, tp + fn), "\n")
spec <- tn / (fp + tn)
cat("Specificity (true negative rate)\n")
cat(rate(tn, fp + tn), "\n")

# A likelihood ratio is a ratio of two binomial proportions: the positive rate among
# the diseased over the positive rate among the disease-free, and the negative rate
# among the diseased over the negative rate among the disease-free. Its interval is
# Koopman's (1984) score interval: the ratios at which the score chi-square, with the
# proportions estimated under the constraint that they have that ratio, reaches
# the selected confidence critical value
koopman <- function(x1, n1, x0, n0, level) {
  est <- (x1 / n1) / (x0 / n0)
  if (x1 + x0 == 0) return(c(est, 0, Inf))
  if (n1 == 0 || n0 == 0) return(c(NA, NA, NA))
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
cat("Likelihood Ratio\n")
lr_pos <- koopman(tp, tp + fn, fp, fp + tn, level = confidence)
cat("LR (positive test) = ", six(lr_pos[1]), " (", six(lr_pos[2]), " to ",
    six(lr_pos[3]), ")\n", sep = "")
lr_neg <- koopman(fn, tp + fn, tn, fp + tn, level = confidence)
cat("LR (negative test) = ", six(lr_neg[1]), " (", six(lr_neg[2]), " to ",
    six(lr_neg[3]), ")\n", sep = "")

# The diagnostic odds ratio: observed, then the conditional maximum likelihood
# estimate with its exact interval, which fisher.test gives
cat("Diagnostic Odds Ratio\n")
cat("Observed odds ratio =", six(tp * tn / (fp * fn)), "\n")
print(fisher.test(counts, conf.level = confidence))

# fisher.test's estimate and limits agree with the report's to about four significant
# figures. Solving the same equations closely reproduces the report: given the
# margins, the true positive count follows the non-central hypergeometric
# distribution with the odds ratio as its parameter; the estimate makes its mean the
# observed count, and each limit puts a tail probability of 2.5% at the observed count
m1 <- tp + fp
n1 <- tp + fn
x <- max(0, m1 - (n - n1)):min(m1, n1)
logd <- dhyper(x, n1, n - n1, m1, log = TRUE)
dens <- function(log_or) {
  w <- exp(logd + x * log_or - max(logd + x * log_or))
  w / sum(w)
}
solve_or <- function(f) exp(uniroot(f, c(-40, 40), tol = 1e-13)$root)
# With tp at the least that it can be the estimate and the lower limit are 0; with tp at the
# greatest the estimate and the upper limit are infinite
least <- tp == min(x)
greatest <- tp == max(x)
cmle <- if (least) 0 else if (greatest) Inf else solve_or(function(lo) sum(x * dens(lo)) - tp)
cmle_lower <- if (least) 0 else solve_or(function(lo) sum(dens(lo)[x >= tp]) - (1 - confidence) / 2)
cmle_upper <- if (greatest) Inf else solve_or(function(lo) sum(dens(lo)[x <= tp]) - (1 - confidence) / 2)
cat("Conditional maximum likelihood estimate = ", six(cmle), " (", six(cmle_lower),
    " to ", six(cmle_upper), ")\n", sep = "")
