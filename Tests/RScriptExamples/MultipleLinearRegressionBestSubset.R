# Multiple linear regression: the StatsDirect help example (Armitage and Berry 1994,
# recovery time after a hypotensive drug, 53 patients) in R, then the NIST Longley
# validation data
yy <- c(7, 10, 18, 4, 10, 13, 21, 12, 9, 65, 20, 31, 23, 22, 13, 9, 50, 12, 11, 8, 26,
        16, 23, 7, 11, 8, 14, 39, 28, 12, 60, 10, 60, 22, 21, 14, 4, 27, 26, 28, 15, 8,
        46, 24, 12, 25, 45, 72, 25, 28, 10, 25, 44)
x1 <- c(2.26, 1.81, 1.78, 1.54, 2.06, 1.74, 2.56, 2.29, 1.80, 2.32, 2.04, 1.88, 1.18,
        2.08, 1.70, 1.74, 1.90, 1.79, 2.11, 1.72, 1.74, 1.60, 2.15, 2.26, 1.65, 1.63,
        2.40, 2.70, 1.90, 2.78, 2.27, 1.74, 2.62, 1.80, 1.81, 1.58, 2.41, 1.65, 2.24,
        1.70, 2.45, 1.72, 2.37, 2.23, 1.92, 1.99, 1.99, 2.35, 1.80, 2.36, 1.59, 2.10,
        1.80)
x2 <- c(66, 52, 72, 67, 69, 71, 88, 68, 59, 73, 68, 58, 61, 68, 69, 55, 67, 67, 68, 59,
        68, 63, 65, 72, 58, 69, 70, 73, 56, 83, 67, 84, 68, 64, 60, 62, 76, 60, 60, 59,
        84, 66, 68, 65, 69, 72, 63, 56, 70, 69, 60, 51, 61)

# R's standard regression: coefficients, t tests, the F test, R squared and the
# adjusted R squared (Ra squared); its residual standard error is the root MSE
fit <- lm(yy ~ x1 + x2)
print(summary(fit))
print(anova(fit))

# The report's lines to 6 places. The partial correlation r of each predictor is
# its t over root(t squared + residual degrees of freedom); the Durbin-Watson
# statistic is the sum of squared successive residual differences over the
# residual sum of squares
six <- function(x) formatC(x, digits = 6, format = "f", drop0trailing = TRUE)
pv <- function(p) {
  if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
s <- summary(fit)$coefficients
df <- fit$df.residual
for (i in 1:3) {
  cat(rownames(s)[i], " b", i - 1, " = ", six(s[i, 1]),
      if (i > 1) paste("  r =", six(s[i, 3] / sqrt(s[i, 3]^2 + df))) else "",
      "  t = ", six(s[i, 3]), "  ", pv(s[i, 4]), "\n", sep = "")
}
a <- anova(fit)
ssreg <- sum(a$"Sum Sq"[1:2])
ssres <- a$"Sum Sq"[3]
cat("Regression", six(ssreg), 2, six(ssreg / 2), "\n")
cat("Residual", six(ssres), df, six(ssres / df), "\n")
cat("Total (corrected)", six(ssreg + ssres), df + 2, "\n")
cat("yy =", six(s[1, 1]), paste0("+", six(s[2, 1])), "x1", six(s[3, 1]), "x2\n")
cat("Root MSE =", six(sqrt(ssres / df)), "\n")
f <- summary(fit)$fstatistic
cat("F =", six(f[1]), " ", pv(pf(f[1], f[2], f[3], lower.tail = FALSE)), "\n")
cat("Multiple correlation coefficient (R) =", six(sqrt(summary(fit)$r.squared)), "\n")
cat("R2 =", paste0(six(100 * summary(fit)$r.squared), "%"), "\n")
cat("Ra2 =", paste0(six(100 * summary(fit)$adj.r.squared), "%"), "\n")
e <- residuals(fit)
cat("Durbin-Watson test statistic =", six(sum(diff(e)^2) / sum(e^2)), "\n")

# The best sub-set, by an independent route: R's own Mallows' Cp, which extractAIC gives
# when its scale is the residual mean square of the full model
fits <- list(lm(yy ~ x1), lm(yy ~ x2), lm(yy ~ x1 + x2))
cps <- sapply(fits, function(m) extractAIC(m, scale = summary(fit)$sigma^2)[2])
best <- fits[[max(which(cps == min(cps)))]]
b <- summary(best)
cat("Selected variables:", paste(labels(best), collapse = ", "), "\n")
cat("F =", six(b$fstatistic[1]), "R2 =", six(b$r.squared), "Mallows' Cp =", six(min(cps)), "\n")
print(b)
t <- coef(b)[, "t value"]
for (i in seq_along(t)) cat(names(t)[i], " b", i - 1, " = ", six(coef(best)[i]),
    if (i > 1) paste("  r =", six(sign(t[i]) * sqrt(1 - 1 / (1 + t[i]^2 / best$df.residual)))), "  t = ", six(t[i]), "  ", pv(coef(b)[i, 4]), "\n", sep = "")
a <- anova(lm(yy ~ 1), best)
cat("Regression", six(a$"Sum of Sq"[2]), a$Df[2], six(a$"Sum of Sq"[2] / a$Df[2]), "\n")
cat("Residual", six(a$RSS[2]), a$Res.Df[2], six(b$sigma^2), "\n")
cat("Total (corrected)", six(a$RSS[1]), a$Res.Df[1], "\n")
cat("Root MSE =", six(b$sigma), "\n")
cat("F =", six(a$F[2]), " ", pv(a$"Pr(>F)"[2]), "\n")
cat("Multiple correlation coefficient (R) =", six(cor(yy, fitted(best))), "\n")
cat("R2 =", paste0(six(100 * b$r.squared), "%"), "\n")
cat("Ra2 =", paste0(six(100 * b$adj.r.squared), "%"), "\n")
cat("Durbin-Watson test statistic =", six(sum(diff(resid(best))^2) / deviance(best)), "\n")
