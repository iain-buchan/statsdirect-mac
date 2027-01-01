# StatsDirect recipe: Linearity of grouped regression (replicates at each level of the predictor), as the help shows it in R.
# From the help's R code (regression_and_correlation/grouped_linearity_replicates.htm); the data and settings above come from the run.
# data: dose = predictor, bd... = outcomes

bd <- lapply(bd, function(v) v[!is.na(v)])   # the groups, without the blanks that pad the shorter columns
# Linearity with replicates of Y: the StatsDirect help example (Armitage and Berry
# 1994, bone density of rats at three log doses of vitamin D; the test workbook's
# columns BD 1_Std, BD 2_Std and BD 3_Std hold the replicates at each dose) in R
x <- rep(dose, lengths(bd))
y <- unlist(bd)
# Equal x values represent one level, even if listed twice. Work from local origins
# to preserve small differences when all the measurements have a large offset.
level <- factor(match(x, unique(x)))
if (nlevels(level) < 2L || length(y) <= nlevels(level))
  stop("Use at least two different levels of x and replicates at one or more levels.")
x <- x - x[1L]
x <- x / max(abs(x))
y <- y - y[1L]

# The test of linearity compares the straight line with the model of a separate
# mean for each dose: R's anova of the two fits gives the deviation from linearity
# (its "Residuals" line is the within dose residual) and the regression line is
# the straight line's own analysis of variance
sd_print_anova <- function(tab) {
  cat(attr(tab, "heading"), sep = "\n")
  printCoefmat(tab, cs.ind = NULL, tst.ind = integer(), zap.ind = integer(),
               has.Pvalue = "Pr(>F)" %in% names(tab), na.print = "")
}
linear <- lm(y ~ x)
means <- lm(y ~ level)
sswithin <- sum(vapply(split(y, level), function(group) {
  d <- group - group[1L]
  sum((d - mean(d))^2)
}, numeric(1)))
if (sswithin > 0) {
  sd_print_anova(anova(linear, means))
  sd_print_anova(anova(linear))
}

# The report's table to 6 places
six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
ssreg <- sum((fitted(linear) - mean(y))^2)
dfdev <- nlevels(level) - 2L
ssdev <- if (dfdev > 0) sum((fitted(linear) - fitted(means))^2) else 0
msdev <- if (dfdev > 0) ssdev / dfdev else NA   # a straight line always fits two levels of x
dfwithin <- length(y) - nlevels(level)
mswithin <- sswithin / dfwithin
fr <- if (mswithin > 0) ssreg / mswithin else NA_real_
fd <- if (mswithin > 0) msdev / mswithin else NA_real_
cat("Due to regression", six(ssreg), 1, six(ssreg), six(fr),
    pv(pf(fr, 1, dfwithin, lower.tail = FALSE)), "\n")
cat("Deviation of x means", six(ssdev), dfdev, six(msdev), six(fd),
    pv(if (dfdev > 0) pf(fd, dfdev, dfwithin, lower.tail = FALSE) else NA_real_), "\n")
cat("Within x residual", six(sswithin), dfwithin, six(mswithin), "\n")
cat("Total", six(ssreg + ssdev + sswithin), length(y) - 1, "\n")
if (mswithin == 0) cat("Neither the regression slope nor linearity can be tested because the replicates do not vary at any level of x.\n")
if (mswithin > 0 && dfdev == 0) cat("Linearity cannot be tested, because a straight line always fits two levels of x\n")
