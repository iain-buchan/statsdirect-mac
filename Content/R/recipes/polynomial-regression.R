# StatsDirect recipe: Polynomial regression, as the help shows it in R.
# From the help's R code (regression_and_correlation/polynomial.htm); the data and settings above come from the run.
# data: kwh = y, size = x
# settings: degree = degree
# hand-edited: preserve native complete-pair and predictor-order preprocessing explicitly.

degree <- as.numeric(degree)
# The native fit removes incomplete pairs, then orders observations by the predictor.
# Keep this explicit: the recorded vectors retain their original worksheet order and missing cells.
complete <- complete.cases(kwh, size)
kwh <- kwh[complete]
size <- size[complete]
ordered <- order(size)
kwh <- kwh[ordered]
size <- size[ordered]
# Polynomial regression: the StatsDirect help example (McClave and Dietrich 1991,
# electricity consumption and home size, degree 2) in R

# R's standard regression on the size and its square (poly with raw = TRUE keeps
# the ordinary powers, so the coefficients are the report's b0, b1 and b2)
fit <- eval(bquote(lm(kwh ~ poly(size, .(degree), raw = TRUE))))
# High powers of the size are so nearly combinations of the lower ones that the computer's
# arithmetic loses figures, and lm() leaves some of them out. From the 6th degree the same curve
# is fitted to the powers of z, the size less the middle of its range over half the range, and
# to_size turns the coefficients of these powers into those of the powers of the size
middle <- 0
half <- 1
to_size <- diag(degree + 1)
if (degree > 5 && length(unique(size)) > degree) {
  middle <- mean(range(size))
  half <- diff(range(size)) / 2
  fit <- eval(bquote(lm(kwh ~ poly((size - .(middle)) / .(half), .(degree), raw = TRUE))))
  for (j in 0:degree) for (i in 0:j) to_size[i + 1, j + 1] <- choose(j, i) * (-middle)^(j - i) / half^j
}
# With a perfect fit the small residuals that are left are rounding, not an error to test anything against
reach <- 8 * .Machine$double.eps * max(abs(kwh))
perfect <- max(abs(residuals(fit))) <= reach
constant <- min(kwh) == max(kwh)
if (!perfect) print(summary(fit))

# The report's lines to 6 places, as for multiple linear regression. With no
# residual degrees of freedom (as many points as coefficients: a quadratic through
# 3 points) R gives NaN for each test, which the report shows as *
six <- function(x) ifelse(is.na(x), "*", formatC(round(x, 6) + 0, digits = 6, format = "f", drop0trailing = TRUE))
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
fit_summary <- suppressWarnings(summary(fit))
if (perfect) fit_summary$r.squared <- if (constant) NA_real_ else 1
if (perfect) fit_summary$adj.r.squared <- if (fit$df.residual > 0) fit_summary$r.squared else NA_real_
s <- fit_summary$coefficients
df <- fit$df.residual
if (half != 1) {   # the coefficients of the powers of the size, with their standard errors, t and P
  b_size <- drop(to_size %*% coef(fit))
  se_size <- if (df > 0) sqrt(diag(to_size %*% vcov(fit) %*% t(to_size))) else NA
  s <- cbind(b_size, se_size, b_size / se_size, 2 * pt(-abs(b_size / se_size), max(df, 1)))
}
lab <- c("Intercept", "x", paste0("x^", seq_len(degree)[-1]))
# With fewer distinct sizes than coefficients some powers cannot be estimated: R gives
# them NA and leaves their rows out of the summary, and the report drops them with
# this warning. What follows is then the polynomial of the powers that are left
kept <- which(!is.na(coef(fit)))
terms <- length(kept) - 1
if (terms < degree) cat(paste(lab[-kept], collapse = ", "),
    "dropped from the model due to very high correlation with other variable(s) included.\n")
lab <- lab[kept]
if (perfect) {
  s[abs(s[, 1]) * apply(abs(outer(size, 0:degree, "^")), 2, max)[kept] <= reach, 1] <- 0
  s[, 3] <- NA_real_
  s[, 4] <- ifelse(df > 0 & s[, 1] != 0, 0, NA_real_)
}
for (i in seq_len(nrow(s))) {
  cat(lab[i], " b", i - 1, "= ", six(s[i, 1]),
      if (i > 1) paste("  r =", six(s[i, 3] / sqrt(s[i, 3]^2 + df))) else "",
      "  t = ", six(s[i, 3]), "  ", pv(s[i, 4]), "\n", sep = "")
}
cat("y =", six(s[1, 1]), paste(paste0(ifelse(s[-1, 1] >= 0, "+", ""), six(s[-1, 1]), " ", lab[-1]), collapse = " "), "\n")
a <- suppressWarnings(anova(fit))
ssreg <- sum(head(a$"Sum Sq", -1))
ssres <- if (perfect) 0 else tail(a$"Sum Sq", 1)
cat("Regression", six(ssreg), terms, six(if (terms > 0) ssreg / terms else NA_real_), "\n")
cat("Residual", six(ssres), df, six(ssres / df), "\n")
cat("Total (corrected)", six(ssreg + ssres), df + terms, "\n")
cat("Root MSE =", six(sqrt(ssres / df)), "\n")
f <- fit_summary$fstatistic
if (is.null(f)) f <- rep(NA_real_, 3)
if (perfect) f[1] <- if (!constant && df > 0) Inf else NA_real_
cat("F =", if (is.infinite(f[1])) "Infinity" else six(f[1]), " ", pv(pf(f[1], f[2], f[3], lower.tail = FALSE)), "\n")
cat("Multiple correlation coefficient (R) =", six(sqrt(fit_summary$r.squared)), "\n")
cat("R2 =", paste0(six(100 * fit_summary$r.squared), "%"), "\n")
cat("Ra2 =", paste0(six(100 * fit_summary$adj.r.squared), "%"), "\n")
e <- residuals(fit)
if (perfect) e[] <- 0
cat("Durbin-Watson test statistic =", six(sum(diff(e)^2) / sum(e^2)), "\n")

# Area under the fitted curve between the smallest and largest home size, by
# integrating the polynomial (a power that was dropped has no part in it), and the
# area under the data by the trapezoidal rule
b <- coef(fit)
b[is.na(b)] <- 0
curve_area <- if (min(size) == max(size)) 0 else
  integrate(function(x) sapply((x - middle) / half, function(z) sum(b * z^(0:degree))), min(size), max(size), rel.tol = 1e-10)$value
cat("AUC (polynomial function) =", six(curve_area), "\n")
trapezia <- sum(diff(size) * (head(kwh, -1) + tail(kwh, -1)) / 2)
cat("AUC (by trapezoidal rule) =", six(trapezia), "\n")
