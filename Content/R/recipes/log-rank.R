# StatsDirect recipe: Log-rank and Wilcoxon tests of survival, as the help shows them in R.
# From the help's R code (survival_analysis/logrank.htm); the data and settings above come from the run.
# data: stage = gid, time = times, dead = deaths, stratum = strata, scores = group_scores
# settings: confidence = gamma, wt_method = wt_method

if (!is.numeric(stage)) stage <- as.integer(factor(stage, levels = unique(stage)))   # groups named in text are numbered in order of appearance
if (!is.null(stratum) && !is.numeric(stratum)) stratum <- as.integer(factor(stratum, levels = unique(stratum)))
# A record with a blank is left out, and a code above 1 stands for that number of deaths
keep <- !is.na(stage) & !is.na(time) & !is.na(dead)
if (!is.null(stratum)) keep <- keep & !is.na(stratum)
record <- rep(which(keep), pmax(1, floor(dead[keep])))
stage <- stage[record]
time <- time[record]
dead <- pmin(1, dead[record])
if (!is.null(stratum)) stratum <- stratum[record]
# Log-rank and Wilcoxon tests: the StatsDirect help example (Armitage and Berry 1994,
# survival in days of lymphoma patients with stage III or stage IV disease; the test
# workbook's Survival worksheet columns Stage group, Time and Censor) in R
pct <- paste0(100 * confidence, "%")
k <- max(stage)   # the number of groups
if (is.null(scores) || length(scores) < k) scores <- seq_len(k)   # for the test for trend with more than two groups
# The trend statistic is unchanged by a shift or a change of units. Remove the common
# offset first, so large scores cannot swamp the small differences of interest in c'Vc.
contrast <- scores[seq_len(k)]
if (max(abs(contrast)) > .Machine$double.xmax / 2) contrast <- contrast / 2
contrast <- contrast - contrast[1]
if (max(abs(contrast)) > 0) contrast <- contrast / max(abs(contrast))
if (!requireNamespace("survival", quietly = TRUE)) install.packages("survival", repos = "https://cloud.r-project.org")
library(survival)

# R's standard test: the log-rank test. Its Observed and Expected are the report's
# observed deaths and extents of exposure to risk of death, and its chi-square is the
# report's, both using the hypergeometric variance at each death time
# An optional comparison from survival may be singular even when the
# individual groups and observed and expected deaths can be reported.
show_survdiff <- function(test) {
  tryCatch({
    if (sum(test$exp > 0) < 2) cat("No comparison by survdiff. Fewer than two groups have expected deaths.\n")
    else print(test)
  }, error = function(e) {
    cat("Survival comparison not made by survdiff. Check the groups at risk and the variance matrix.\n")
  })
}
if (any(dead == 1)) show_survdiff(survdiff(Surv(time, dead) ~ stage))

six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}

# The report's statistics from the formulae above, for groups numbered 1 to k. At each
# distinct time the numbers at risk and the deaths in each group give the expected
# deaths, the weighted score U and its variance matrix V. The log-rank weight is 1.
# The Peto-Prentice weight is a survivor function estimate: the product over the
# distinct times up to and including the current time of (n - d + 1) / (n + 1).
# The chi-square drops the last group's row and column, as V is singular. There is no
# chi-square if what is left is singular too, as it is without a death. The test for trend
# compares the sum of the scores of the groups times U with its variance.
rank_test <- function(time, dead, group, wilcoxon = FALSE) {
  O <- tabulate(group[dead == 1], k)
  E <- numeric(k)
  U <- numeric(k)
  V <- matrix(0, k, k)
  surv <- 1
  for (t in sort(unique(time))) {
    atrisk <- time >= t
    n <- sum(atrisk)
    ni <- tabulate(group[atrisk], k)
    d <- sum(dead[time == t])
    di <- tabulate(group[time == t & dead == 1], k)
    surv <- surv * (n - d + 1) / (n + 1)
    w <- if (!wilcoxon) 1 else if (wt_method == "2") n / (length(time) + 1) else if (wt_method == "3") sqrt(n) else surv
    E <- E + d * ni / n
    U <- U + w * (di - d * ni / n)
    if (n > 1) {
      V <- V + w^2 * (diag(ni * n, k) - outer(ni, ni)) * d * (n - d) / (n^2 * (n - 1))
    }
  }
  list(O = O, E = E, U = U, V = V)
}
show_chi <- function(r, label) {
  chi <- tryCatch(sum(r$U[-k] * solve(r$V[-k, -k], r$U[-k])), error = function(e) NA)
  cat(label, six(chi), " ", pv(pchisq(chi, k - 1, lower.tail = FALSE)), "\n")
  if (k > 2) {
    variance <- sum(outer(contrast, contrast) * r$V)
    trend <- if (variance > 0) sum(r$U * contrast)^2 / variance else NA_real_
    cat("Chi-square for trend =", six(trend), " ", pv(pchisq(trend, 1, lower.tail = FALSE)), "\n")
  }
}
show_test <- function(r, groups = TRUE) {
  if (groups) {
    for (i in seq_along(r$O)) {
      cat("For group", i, "\n")
      cat("Observed deaths =", r$O[i], "\n")
      cat("Extent of exposure to risk of death =", six(r$E[i]), "\n")
      cat("Relative rate =", six(r$O[i] / r$E[i]), "\n")
    }
  }
  cat("test statistics:", six(r$U), "\n")
  cat("variance-covariance matrix:\n")
  for (i in seq_along(r$O)) cat(six(r$V[i, ]), "\n")
  show_chi(r, "Chi-square for equivalence of death rates =")
}
cat("Log-rank (Peto):\n")
lr <- rank_test(time, dead, stage)
show_test(lr)

# Hazard ratio: the ratio of the relative rates, with the approximate interval from the
# standard error of its log given above
hazard_ratios <- function(O, E, level = 0.95) {
  cat("Hazard Ratio (approximate", pct, "confidence interval)\n")
  for (i in 1:(k - 1)) for (j in (i + 1):k) {
    hr <- (O[i] / E[i]) / (O[j] / E[j])
    half <- if (O[i] > 0 && O[j] > 0) qnorm((1 + level) / 2) * sqrt(1 / E[i] + 1 / E[j]) else NA
    cat("Group ", i, " vs. Group ", j, " = ", six(hr), " (", six(hr * exp(-half)), " to ",
        six(hr * exp(half)), ")\n", sep = "")
  }
}
hazard_ratios(lr$O, lr$E, level = confidence)

# With two groups, the conditional maximum likelihood estimate: a 2 by 2 table at each death time (deaths
# and survivors by group among those at risk) and the exact test of a common odds
# ratio across the tables. R's estimate, interval and two sided P agree with the
# report's Fisher figures to five decimal places
death_tables <- function(time, dead, group) {
  cells <- numeric(0)
  for (t in sort(unique(time[dead == 1]))) {
    atrisk <- time >= t
    ni <- tabulate(group[atrisk], 2)
    di <- tabulate(group[time == t & dead == 1], 2)
    if (all(ni > 0)) cells <- c(cells, di, ni - di)
  }
  array(cells, c(2, 2, length(cells) / 4))
}
tables <- if (k == 2 && any(dead == 1)) death_tables(time, dead, stage)
if (is.null(tables) || dim(tables)[3] == 0) {
  if (k == 2) cat("Conditional maximum likelihood estimates: * (nobody died with both groups at risk)\n")
} else {
# R uses uniroot's default tolerance for the estimate and limits. The report
# values below use tighter roots, so the last digits can differ.
print(if (dim(tables)[3] > 1) mantelhaen.test(tables, exact = TRUE, conf.level = confidence) else
        fisher.test(tables[, , 1], conf.level = confidence))   # one time of death gives one table

# The same from the conditional distribution of the total deaths in group 1 given the
# margins of every table: the product of the hypergeometric polynomials of the tables,
# scaled as it grows to stay within range. Each side's P counts the observed value in
# full (Fisher) or by half (mid-P); the two sided Fisher P sums the probabilities no
# larger than the observed value's, and the two sided mid-P is twice the smaller side.
# A limit is the ratio at which a tail probability equals half of one minus the level
poly <- 1
low <- 0
for (i in seq_len(dim(tables)[3])) {
  n1 <- sum(tables[1, , i])
  n0 <- sum(tables[2, , i])
  m1 <- sum(tables[, 1, i])
  a <- max(0, m1 - n0):min(m1, n1)
  coef <- choose(n1, a) * choose(n0, m1 - a)
  product <- numeric(length(poly) + length(coef) - 1)
  for (j in seq_along(coef)) {
    at <- j - 1 + seq_along(poly)
    product[at] <- product[at] + poly * coef[j]
  }
  poly <- product / max(product)
  low <- low + a[1]
}
support <- low + seq_along(poly) - 1
A <- sum(tables[1, 1, ])
observed <- which(support == A)
prob <- function(ratio) {
  lp <- log(poly) + (support - low) * log(ratio)
  p <- exp(lp - max(lp))
  p / sum(p)
}
p <- prob(1)
upper <- sum(p[observed:length(p)])
lower <- sum(p[1:observed])
upper_mid <- upper - p[observed] / 2
tail <- function(log_ratio, target, half) {
  q <- prob(exp(log_ratio))
  sum(q[observed:length(q)]) - half * q[observed] - target
}
limit <- function(target, half) {
  exp(uniroot(tail, c(-30, 30), target = target, half = half, tol = 1e-12)$root)
}
mean_deaths <- function(log_ratio) sum(prob(exp(log_ratio)) * support) - A
# With A at the least that it can be the estimate and the lower limits are 0; with A at the
# greatest the estimate and the upper limits are infinite.
least <- observed == 1
greatest <- !least && observed == length(poly)
cmle <- if (least) 0 else if (greatest) Inf else exp(uniroot(mean_deaths, c(-30, 30), tol = 1e-12)$root)
from <- function(half) if (least) 0 else limit((1 - confidence) / 2, half)
to <- function(half) if (observed == length(poly)) Inf else limit((1 + confidence) / 2, 1 - half)
cat("Conditional maximum likelihood estimates:\n")
cat("Hazard Ratio =", six(cmle), "\n")
cat("Exact Fisher", pct, "confidence interval =", six(from(0)), "to", six(to(0)), "\n")
cat("Exact Fisher one sided ", pv(min(upper, lower)), ", two sided ",
    pv(sum(p[p <= p[observed] * (1 + 1e-7)])), "\n", sep = "")
cat("Exact mid-P", pct, "confidence interval =", six(from(0.5)), "to", six(to(0.5)), "\n")
cat("Exact mid-P one sided ", pv(min(upper_mid, 1 - upper_mid)), ", two sided ",
    pv(min(1, 2 * min(upper_mid, 1 - upper_mid))), "\n", sep = "")
}

# Generalised Wilcoxon test. R's nearest is the Peto and Peto modification, with the
# Kaplan-Meier estimate as the weight (rho = 1): chi-square 5.45, against the report's
# 5.488 with the Peto-Prentice weight described above
if (any(dead == 1)) show_survdiff(survdiff(Surv(time, dead) ~ stage, rho = 1))
wilcoxon_name <- c("Peto-Prentice", "Gehan-Breslow", "Tarone-Ware")[as.integer(wt_method)]
cat("Generalised Wilcoxon (", wilcoxon_name, "):\n", sep = "")
show_test(rank_test(time, dead, stage, wilcoxon = TRUE), groups = FALSE)

# A stratified run: the test within each stratum, then the scores and variance matrices summed over the strata for the combined test
if (!is.null(stratum)) {
  strata <- sort(unique(stratum))
  if (any(dead == 1)) show_survdiff(survdiff(Surv(time, dead) ~ stage + strata(stratum)))
  combined <- function(wilcoxon) {
    total <- NULL
    for (s in strata) {
      r <- rank_test(time[stratum == s], dead[stratum == s], stage[stratum == s], wilcoxon)
      cat("STRATUM", s, "of", length(strata), "\n")
      show_test(r, groups = !wilcoxon)
      total <- if (is.null(total)) r else Map("+", total, r)
    }
    cat("COMBINED STRATA: group, deaths, extent of exposure to risk of death, relative rate\n")
    for (i in seq_along(total$O)) cat(i, total$O[i], six(total$E[i]), six(total$O[i] / total$E[i]), "\n")
    show_chi(total, "overall chi-square =")
    total
  }
  cat("Log-rank (Peto), stratified:\n")
  total <- combined(wilcoxon = FALSE)
  hazard_ratios(total$O, total$E, level = confidence)
  cat("Generalised Wilcoxon (", wilcoxon_name, "), stratified:\n", sep = "")
  total <- combined(wilcoxon = TRUE)
}

