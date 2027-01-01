# StatsDirect recipe: One way analysis of variance, as the help shows it in R.
# From the help's R code (analysis_of_variance/one_way.htm); the data and settings above come from the run.
# data: groups...
# hand-edited: the data come from the run, as the header says

# One way analysis of variance: the StatsDirect help example (Armitage and Berry
# 1994, worms recovered from four groups of rats) in R
groups <- lapply(groups, function(v) v[!is.na(v)])   # missing values are left out
worms <- unlist(groups)
group <- factor(rep(names(groups), lengths(groups)), levels = names(groups))

# R's standard analysis gives the same table: its "group" line is Between
# Groups and its "Residuals" line is Within Groups
# A common offset keeps the small contrasts in the fit without changing
# the response, fitted values or group labels to a different scale.
limits <- range(worms)
# Subtraction is exact for same-sign readings within a factor of two.
# The gap between groups can dwarf the variation within either group.
origin <- if (diff(limits) <= min(abs(limits))) limits[1] else 0
fit <- if (origin == 0) aov(worms ~ group) else
  aov(worms ~ group, offset = rep(origin, length(worms)))
# When every group is constant, the residual mean square is zero. The
# variance ratio is infinite for different means and undefined for equal means.
if (all(vapply(groups, function(x) length(unique(x)) <= 1L, logical(1)))) {
  a <- suppressWarnings(anova(fit))
  a$"Sum Sq" <- c(sum(((worms - origin) - mean(worms - origin))^2), 0)
  a$"Mean Sq" <- a$"Sum Sq" / a$Df
  different <- a$"Sum Sq"[1] > 0 && a$Df[2] > 0
  a$"F value"[1] <- if (different) Inf else NA_real_
  a$"Pr(>F)"[1] <- if (different) 0 else NA_real_
} else {
  a <- if (origin == 0) anova(fit) else summary(fit)[[1L]]
  # Keep small mean squares visible beside a large contrast.
  printCoefmat(a, cs.ind = NULL, tst.ind = integer(), zap.ind = integer(),
               has.Pvalue = "Pr(>F)" %in% names(a), na.print = "")
}

# The report's lines to 6 places
six <- function(x) {
  if (is.na(x)) "*" else if (is.infinite(x)) "Infinity" else
    formatC(x, digits = 6, format = "f", drop0trailing = TRUE)
}
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
cat("Between Groups", six(a$"Sum Sq"[1]), a$Df[1], six(a$"Mean Sq"[1]), "\n")
cat("Within Groups", six(a$"Sum Sq"[2]), a$Df[2], six(a$"Mean Sq"[2]), "\n")
cat("Corrected Total", six(sum(a$"Sum Sq")), sum(a$Df), "\n")
cat("F (variance ratio) =", six(a$"F value"[1]), " ", pv(a$"Pr(>F)"[1]), "\n")

