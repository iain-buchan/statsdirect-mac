# StatsDirect recipe: the best sub-set of the predictors, found after the multiple linear regression above.
# settings: kept = selectedPredictors, selector = selector
# hand-edited: the search StatsDirect makes for this follow-on; the data are the regression's

# Every sub-set of the predictors that has those to be kept is fitted, the smaller ones first. The best
# is the one with the least Mallows' Cp or, if that was asked for, with the largest F. Cp is the residual
# sum of squares over the residual mean square of the full model, less n - 2p for the p coefficients of
# the sub-set, so the full model has a Cp of its number of coefficients
candidates <- names(predictors)[!is.na(if (intercept) coef(fit)[-1] else coef(fit))]
terms_of <- setNames(sd_terms, names(predictors))[candidates]
always <- which(as.logical(unlist(kept)))
largest_f <- identical(selector, "maximumF")
x <- model.matrix(fit)[, !is.na(coef(fit)), drop = FALSE]
y <- model.response(model.frame(fit))
w <- if (is.null(weights)) rep(1, length(y)) else weights
total_ss <- sum(w * (y - if (intercept) weighted.mean(y, w) else 0)^2)
full_ms <- sum(w * residuals(fit)^2) / fit$df.residual
if (!is.finite(full_ms) || full_ms == 0) {
  full_ms <- NA_real_
  cat("Mallows' Cp is unavailable without a positive residual mean square for the full model.\n")
}
best <- NULL
for (size in seq_along(candidates)) for (chosen in combn(length(candidates), size, simplify = FALSE)) {
  if (!all(always %in% chosen)) next
  columns <- if (intercept) c(1, chosen + 1) else chosen
  residual_ss <- sum(lm.wfit(x[, columns, drop = FALSE], y, w)$residuals^2 * w)
  f_all <- ((total_ss - residual_ss) / size) / (residual_ss / (length(y) - length(columns)))
  cp <- residual_ss / full_ms - (length(y) - 2 * length(columns))
  if (is.na(if (largest_f) f_all else cp)) next
  if (is.null(best) || (if (largest_f) f_all > best$f else cp <= best$cp))
    best <- list(chosen = chosen, f = f_all, r2 = 1 - residual_ss / total_ss, cp = cp)
}
if (is.null(best)) {
  cat("No eligible sub-set has the requested selection statistic.\n")
} else {
  cat("\nSelected variables:", paste(candidates[best$chosen], collapse = ", "), "\n")
  cat("F =", six(best$f), "\nR2 =", six(best$r2), "\nMallows' Cp =", six(best$cp), "\n")

  # The regression on the sub-set, then the lines of the report to 6 places as above
  subset_model <- reformulate(terms_of[best$chosen], response = as.name(sd_own[1]), intercept = intercept)
  subset_fit <- eval(bquote(lm(.(subset_model), data = sd_data, weights = .(as.name(sd_own[2])))))
  subset_summary <- summary(subset_fit)
  print(subset_summary)
  s <- subset_summary$coefficients
  df <- subset_fit$df.residual
  for (i in seq_len(nrow(s))) {
    cat(rownames(s)[i], " b", if (intercept) i - 1 else i, " = ", six(s[i, 1]),
        if (!intercept || i > 1) paste("  r =", six(s[i, 3] / sqrt(s[i, 3]^2 + df))) else "",
        "  t = ", six(s[i, 3]), "  ", pv(s[i, 4]), "\n", sep = "")
  }
  k <- length(best$chosen)
  ssres <- sum(w * residuals(subset_fit)^2)
  ssreg <- total_ss - ssres
  cat("Regression", six(ssreg), k, six(ssreg / k), "\n")
  cat("Residual", six(ssres), df, six(ssres / df), "\n")
  cat(if (intercept) "Total (corrected)" else "Total (uncorrected)", six(total_ss), df + k, "\n")
  cat("Root MSE =", six(sqrt(ssres / df)), "\n")
  cat("F =", six(best$f), " ", pv(pf(best$f, k, df, lower.tail = FALSE)), "\n")
  cat("Multiple correlation coefficient (R) =", six(sqrt(best$r2)), "\n")
  cat("R2 =", paste0(six(100 * best$r2), "%"), "\n")
  cat("Ra2 =", paste0(six(100 * subset_summary$adj.r.squared), "%"), "\n")
  e <- residuals(subset_fit)
  cat("Durbin-Watson test statistic =", six(sum(diff(e)^2) / sum(e^2)), "\n")
}
