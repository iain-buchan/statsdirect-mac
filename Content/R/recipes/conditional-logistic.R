# StatsDirect recipe: Conditional logistic regression of matched sets, as the help shows it in R.
# From the help's R code (regression_and_correlation/conditional_logistic.htm); the data and settings above come from the run.
# data: stratum = stratum, case = case-control, predictors... = predictors
# settings: confidence = gamma

if (length(stratum) != length(case) || any(lengths(predictors) != length(case)))
  stop("Matched-set identifiers, case indicators and predictors must have equal lengths.")
lowbwt <- as.data.frame(predictors, optional = TRUE)
sd_own <- tail(make.unique(c(names(lowbwt), "PAIRID", "LBWT")), 2)
lowbwt[sd_own] <- list(stratum, case)
# Conditional logistic regression: the StatsDirect help example (Hosmer and Lemeshow
# 1989, low birth weight in 56 matched pairs) in R. The data are the test workbook's
# Regression worksheet columns PAIRID, LBWT, RACE, LWT, SMOKE, PTD, HT and UI.

# R's conditional logistic regression is in the survival package, which comes with
# R: the strata are the matched pairs. The last place of the widest odds ratio
# limits depends on where the iterations stop, in R as in StatsDirect
if (!requireNamespace("survival", quietly = TRUE)) install.packages("survival", repos = "https://cloud.r-project.org")
library(survival)
sd_terms <- encodeString(names(predictors), quote = "`")
sd_terms[names(predictors) == "."] <- "I(`.`)"
# A predictor that does not vary within the strata, or that can be worked out from those before it, has no coefficient
# of its own. R gives NA for it, but stops if it has one value throughout: such a predictor is left out of the model here
sd_flat <- vapply(predictors, function(v) length(unique(v)) < 2, logical(1))
model <- reformulate(c(sd_terms[!sd_flat],
                       paste0("strata(", encodeString(sd_own[1], quote = "`"), ")")), as.name(sd_own[2]))
fit <- clogit(model, data = lowbwt)
if (!all(sd_flat)) print(summary(fit, conf.int = confidence))

# The report's lines to 6 places. The deviance is -2 times the log likelihood, the
# likelihood ratio chi-square compares it with the model of no predictors (whose
# log likelihood is -56 log 2 for 56 pairs), and McFadden's pseudo R-square is 1
# minus the ratio of the two log likelihoods
six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
ll <- tail(fit$loglik, 1)
ll0 <- fit$loglik[1]
cat("Deviance (-2 log likelihood) =", six(-2 * ll), "\n")
cat("Deviance (likelihood ratio) chi-square =", six(2 * (ll - ll0)), " ",
    pv(if (all(sd_flat)) NA else pchisq(2 * (ll - ll0), sum(!is.na(coef(fit))), lower.tail = FALSE)), "\n")
cat("Pseudo (McFadden) R-square =", six(1 - ll / ll0), "\n")
s <- if (!all(sd_flat)) summary(fit)$coefficients
lab <- rownames(s)
estimated <- if (!all(sd_flat)) which(!is.na(s[, "coef"]))
for (i in estimated) {
  cat(lab[i], six(s[i, "coef"]), six(s[i, "se(coef)"]), " z =", six(s[i, "z"]), " ",
      pv(s[i, "Pr(>|z|)"]), "\n")
}
for (name in c(names(predictors)[sd_flat], setdiff(lab, lab[estimated]))) cat(name, "* error: drop this variable *\n")
ci <- if (!all(sd_flat)) summary(fit, conf.int = confidence)$conf.int
for (i in estimated) {
  cat(lab[i], six(ci[i, 1]), six(ci[i, 3]), "to",
      six(ci[i, 4]), "\n")
}
