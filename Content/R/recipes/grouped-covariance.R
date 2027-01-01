# StatsDirect recipe: Grouped linear regression with covariance analysis, as the help shows it in R.
# From the help's R code (regression_and_correlation/grouped_covariance.htm); the data and settings above come from the run.
# nested: gcd = gcd
# settings: confidence = ci, mx0 = mx0-prompted

# gcd: the groups, each the predictor's levels first and then the outcome's replicates at each level
groups <- setNames(lapply(gcd, function(g) list(x = g[[1]], y = unname(g[-1]))), sapply(gcd, function(g) names(g)[1]))
k <- length(groups)
# Grouped linear regression with covariance analysis: the StatsDirect help example
# (Armitage and Berry 1994, bone density of rats given three preparations of
# vitamin D at several log doses, with replicate scores at each dose; the test
# workbook's columns Log Dose_Std, BD 1_Std to BD 3_Std, Log Dose_I, BD 1_I to
# BD 5_I, Log Dose_F and BD 1_F to BD 3_F) in R

# One row per rat: its group, log dose and score
pct <- paste0(100 * confidence, "%")
d <- do.call(rbind, lapply(names(groups), function(g) {
  data.frame(group = g, x = rep(groups[[g]]$x, lengths(groups[[g]]$y)),
             y = unlist(groups[[g]]$y))
}))
d$group <- factor(d$group, levels = names(groups))
# Changing the origins leaves all slopes and comparisons unchanged.
# Keep the original measurements for the plot and the corrected means.
observations <- d
x0 <- d$x[1]
y0 <- d$y[1]
d$x <- d$x - x0
d$y <- d$y - y0
if (any(tapply(d$x, d$group, function(x) length(unique(x)) < 2L)))
  stop("Each group needs at least two different predictor values.")

# R's standard comparison of the regression lines: separate lines against a
# common slope (the "group:x" line is the between slopes test) and the common
# slope itself, each against the residual about the separate lines
sd_print_anova <- function(tab) {
  cat(attr(tab, "heading"), sep = "\n")
  printCoefmat(tab, cs.ind = NULL, tst.ind = integer(), zap.ind = integer(),
               has.Pvalue = "Pr(>F)" %in% names(tab), na.print = "")
}
separate <- lm(y ~ group * x, data = d)
if (!all(residuals(separate) == 0)) {
  sd_print_anova(anova(lm(y ~ group + x, data = d), separate))
  sd_print_anova(anova(separate))
}

# The report's table to 6 places: the common slope, the difference between the
# slopes, the residual about the separate lines and the within groups total
six <- function(x) ifelse(is.na(x), "*", formatC(round(x, 6) + 0, digits = 6, format = "f", drop0trailing = TRUE))
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
a <- anova(separate)
ss_common <- a["x", "Sum Sq"]
ss_between <- a["group:x", "Sum Sq"]
ss_res <- a["Residuals", "Sum Sq"]
df_res <- a["Residuals", "Df"]
ms_res <- ss_res / df_res
if (isTRUE(ms_res == 0)) cat("The separate lines have zero residual variance. Undefined tests are shown as *.\n")
cat("Common slope", six(ss_common), 1, six(ss_common), six(ss_common / ms_res),
    pv(pf(ss_common / ms_res, 1, df_res, lower.tail = FALSE)), "\n")
df_between <- a["group:x", "Df"]
ms_between <- ss_between / df_between
vr_between <- ms_between / ms_res
cat("Between slopes", six(ss_between), df_between, six(ms_between), six(vr_between),
    pv(pf(vr_between, df_between, df_res, lower.tail = FALSE)), "\n")
cat("Separate residuals", six(ss_res), df_res, six(ms_res), "\n")
within <- sum(tapply(d$y, d$group, function(v) sum((v - mean(v))^2)))
cat("Within groups", six(within), nrow(d) - k, "\n")

# Each pair of slopes: their difference with its confidence interval and t test on
# the residual mean square about the separate lines
slope <- function(g) coef(lm(y ~ x, data = d[d$group == g, ]))[2]
ssx <- function(g) with(d[d$group == g, ], sum((x - mean(x))^2))
tcrit <- qt((1 + confidence) / 2, df_res)
for (pair in combn(k, 2, simplify = FALSE)) {
  g1 <- names(groups)[pair[1]]
  g2 <- names(groups)[pair[2]]
  se <- sqrt(ms_res * (1 / ssx(g1) + 1 / ssx(g2)))
  dif <- abs(slope(g1) - slope(g2))
  t <- (slope(g1) - slope(g2)) / se
  cat("slope", pair[1], "(", g1, ") v slope", pair[2], "(", g2, ") =",
      six(slope(g1)), "v", six(slope(g2)), "\n")
  cat("  Difference (", pct, "CI) =", six(dif), "(", six(dif - tcrit * se), "to",
      six(dif + tcrit * se), ")  t =", six(t), " ", pv(2 * pt(-abs(t), df_res)), "\n")
}

# The covariance analysis compares the groups at the same log dose, with the lines
# made parallel. The uncorrected table holds the sums of squares and products of
# the scores (YY), the products with log dose (xY) and the log doses (xx): between
# the groups, within them and in total, over every rat
n_g <- table(d$group)
sy_g <- tapply(d$y, d$group, sum)
sx_g <- tapply(d$x, d$group, sum)
syy_b <- sum(sy_g^2 / n_g) - sum(d$y)^2 / nrow(d)
sxx_b <- sum(sx_g^2 / n_g) - sum(d$x)^2 / nrow(d)
sxy_b <- sum(sx_g * sy_g / n_g) - sum(d$x) * sum(d$y) / nrow(d)
syy_t <- sum((d$y - mean(d$y))^2)
sxx_t <- sum((d$x - mean(d$x))^2)
sxy_t <- sum((d$x - mean(d$x)) * (d$y - mean(d$y)))
cat("Uncorrected: Between groups", six(syy_b), six(sxy_b), six(sxx_b), k - 1, "\n")
cat("Uncorrected: Within", six(syy_t - syy_b), six(sxy_t - sxy_b), six(sxx_t - sxx_b),
    nrow(d) - k, "\n")
cat("Uncorrected: Total", six(syy_t), six(sxy_t), six(sxx_t), nrow(d) - 1, "\n")

# The corrected table is R's comparison of the parallel lines model with a single
# line: the drop in residual sum of squares is the between groups sum of squares,
# and the parallel lines model's residual is the corrected within groups sum
common <- lm(y ~ x, data = d)
parallel <- lm(y ~ x + group, data = d)
cv <- anova(common, parallel)
if (!all(residuals(parallel) == 0)) sd_print_anova(cv)
css_w <- cv$RSS[2]
df_w <- cv$Res.Df[2]
css_b <- cv$"Sum of Sq"[2]
vr <- (css_b / (k - 1)) / (css_w / df_w)
cat("Corrected: Between groups", six(css_b), k - 1, six(css_b / (k - 1)), six(vr), "\n")
cat("Corrected: Within", six(css_w), df_w, six(css_w / df_w), "\n")
cat("Corrected: Total", six(cv$RSS[1]), cv$Res.Df[1], "\n")
cat(pv(pf(vr, k - 1, df_w, lower.tail = FALSE)), "\n")

# Corrected means: each group's line at the mean log dose of all the rats, with
# the standard error R gives for a prediction from the parallel lines model
if (!exists("mx0")) mx0 <- x0 + mean(d$x)   # the baseline the run asked for, else the mean of all x
at_mean <- predict(parallel, newdata = data.frame(x = mx0 - x0, group = names(groups)),
                   se.fit = TRUE)
at_mean$fit <- at_mean$fit + y0
cat("Corrected Y means +/- SE for baseline mean predictor of", six(mx0), ":\n")
for (g in seq_len(k)) cat("  Y' =", six(at_mean$fit[g]), "+/-", six(at_mean$se.fit[g]), "\n")

# The vertical separations of the lines are the differences between the group
# terms of the parallel lines model (the first group is the baseline, so its
# term is zero), with their standard errors from the model's covariance matrix
bs <- coef(parallel)["x"]
cat("Line separations (common slope =", six(bs), "):\n")
others <- paste0("group", names(groups)[-1])
term <- c(0, coef(parallel)[others])
v <- matrix(0, k, k)
v[-1, -1] <- vcov(parallel)[others, others]
tcrit <- qt((1 + confidence) / 2, df_w)
for (pair in combn(k, 2, simplify = FALSE)) {
  g1 <- pair[1]
  g2 <- pair[2]
  sep <- term[g1] - term[g2]
  se <- sqrt(v[g1, g1] + v[g2, g2] - 2 * v[g1, g2])
  cat("  line", g1, "vs line", g2, "Vertical separation =", six(sep), pct, "CI =",
      six(sep - tcrit * se), "to", six(sep + tcrit * se), " t =", six(sep / se),
      paste0("(", df_w, " df)"), pv(2 * pt(-abs(sep / se), df_w)), "\n")
}

# The report ends with a plot of the scores against log dose with the three fitted
# lines
plot(observations$x, observations$y, pch = as.numeric(d$group), col = as.numeric(d$group),
     xlab = paste(names(groups), collapse = " "), ylab = "Y Replicates",
     main = "Grouped linear regression")
for (g in seq_len(k)) {
  dg <- d[d$group == names(groups)[g], ]
  ends <- par("usr")[1:2]
  lines(ends, y0 + predict(lm(y ~ x, data=dg), data.frame(x=ends-x0)), col=g)
}
legend("bottomright", legend = names(groups), pch = seq_len(k), col = seq_len(k), bty = "n")
