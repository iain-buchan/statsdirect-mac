# StatsDirect recipe: Multiple linear regression, as the help shows it in R.
# From the help's R code (regression_and_correlation/multiple_linear.htm); the data and settings above come from the run.
# data: outcome = outcome, predictors... = predictors, weights = weights
# settings: confidence = ci, intercept = calculateIntercept

# Multiple linear regression: the StatsDirect help example (Armitage and Berry 1994,
# recovery time after a hypotensive drug, 53 patients) in R

# R's standard regression: coefficients, t tests, the F test, R squared and the
# adjusted R squared (Ra squared); its residual standard error is the root MSE
# Zero prior weights are excluded from the fitted sample and residual sequence.
keep <- complete.cases(outcome, predictors, weights)
if (!is.null(weights) && any(weights < 0, na.rm = TRUE)) stop("Weights must not be negative.")
if (!is.null(weights)) keep <- keep & weights > 0
outcome <- outcome[keep]
predictors <- lapply(predictors, function(v) v[keep])
if (!is.null(weights)) weights <- weights[keep]
sd_data <- as.data.frame(predictors, optional = TRUE)
sd_own <- tail(make.unique(c(names(sd_data), "outcome", "weights")), 2)
sd_data[sd_own] <- list(outcome, if (is.null(weights)) rep(1, length(outcome)) else weights)
sd_terms <- encodeString(names(predictors), quote = "`")
sd_terms[names(predictors) == "."] <- "I(`.`)"
# Centre a tightly clustered single predictor before assessing rank.
x0 <- 0
if (intercept && length(predictors) == 1L) {
  x_span <- diff(range(sd_data[[1L]]))
  if (x_span > 0 && x_span <= sqrt(.Machine$double.neg.eps) * max(abs(sd_data[[1L]]))) {
    x0 <- min(sd_data[[1L]])
    sd_data[[1L]] <- sd_data[[1L]] - x0
  }
}
model <- reformulate(sd_terms, response = as.name(sd_own[1]), intercept = intercept)
fit <- eval(bquote(lm(.(model), data = sd_data, weights = .(as.name(sd_own[2])))))
# With a perfect fit the small residuals left by QR are rounding, not a
# variance estimate. Compare on the scale of the variation being explained.
span <- if (intercept) diff(range(outcome)) else max(abs(outcome))
reach <- 4 * .Machine$double.eps * span
# A large common baseline or fitted trend can mask small, real
# residuals. Remove a design component, then reuse the same pivoted QR
# decomposition on the remainder. Try an exact whole-number trend first.
remainder_fit <- NULL
shift <- numeric(length(coef(fit)))
if (intercept && span > 0 && abs(outcome[1]) * sqrt(.Machine$double.eps) > span) {
  shift[1] <- outcome[1]
} else if (span > 0 && fit$rank > 0 && max(abs(residuals(fit))) <= sqrt(.Machine$double.eps) * span) {
  # QR can lose half the available digits well before a fit looks perfect.
  # This threshold triggers a precision check only. It never sets residuals to zero.
  design <- model.matrix(fit)
  # Use the common binary unit of each column, so e.g. x and x/2
  # have the same integer coordinates and lead to the same decision.
  lead <- contributions <- numeric(ncol(design))
  for (h in which(is.finite(coef(fit)) & coef(fit) != 0)) {
    base <- max(abs(design[, h]))
    if (base == 0) next
    unit <- 2^min(1023, floor(log2(base)))
    column <- design[, h] / unit
    while (max(abs(column)) < 2^52 && any(column != trunc(column))) {
      column <- column * 2
      unit <- unit / 2
    }
    if (unit > 0 && all(column == trunc(column))) {
      contributions[h] <- round(signif(coef(fit)[h] * unit, 12))
      lead[h] <- contributions[h] / unit
    }
  }
  if (all(is.finite(lead))) {
    # Require exact products before taking the trend out. Large whole
    # contributions may all share a power of two, as a change of units.
    spacing <- 2^max(0, ceiling(log2(max(drop(abs(design) %*% abs(lead))))) - 53)
    if (is.finite(spacing) && all(contributions / spacing == trunc(contributions / spacing)) &&
        all(drop(abs(design) %*% abs(lead / spacing)) <= 2^53) &&
        max(abs(outcome - drop(design %*% lead))) < span / 32)
      shift[] <- lead
  }
  # The units of a predictor may prevent a small remainder with integer
  # products. When one term dominates, recover its rounding error by
  # splitting both factors (Dekker) before subtracting from the response.
  scale_y <- max(abs(outcome))
  if (scale_y >= 1e8 && scale_y <= 2^53 &&
      max(abs(outcome - drop(design %*% shift))) > 32 * .Machine$double.eps * scale_y) {
    split_high <- function(x) {
      z <- (2^27 + 1) * x
      z - (z - x)
    }
    for (h in which(is.finite(coef(fit)) & coef(fit) != 0)) {
      xh <- design[, h]
      bh <- unname(coef(fit)[h])
      if (max(abs(xh), abs(bh)) > 1e140) next
      product <- xh * bh
      residual <- outcome - product
      if (max(abs(residual)) > sqrt(.Machine$double.eps) * scale_y) next
      high_x <- split_high(xh)
      high_b <- split_high(bh)
      low_x <- xh - high_x
      low_b <- bh - high_b
      correction <- ((high_x * high_b - product) + high_x * low_b + low_x * high_b) + low_x * low_b
      remainder_fit <- residual - correction
      shift[] <- 0
      shift[h] <- bh
      break
    }
  }
  # A change of response units can put the same departure below the
  # absolute rounding threshold. Check a dominant line on a binary scale.
  if (intercept && is.null(weights) && length(predictors) == 1L && fit$rank == 2L &&
      scale_y >= 2^-400 && scale_y < 2^30 && max(abs(design[, 2L]), abs(coef(fit)[2L])) <= 1e140) {
    xx <- design[, 2L]
    slope <- unname(coef(fit)[2L])
    factor_y <- 2^(49 - floor(log2(scale_y)))
    for (candidate in unique(c(round(slope * factor_y) / factor_y, slope))) {
      product <- xx * candidate
      origin <- round(mean(range(outcome - product)) * factor_y) / factor_y
      if (max(abs((outcome - product) - origin)) > sqrt(.Machine$double.neg.eps) * scale_y) next
      # Recover the rounding error in each product by splitting the factors.
      split_high <- function(v) {
        w <- (2^27 + 1) * v
        w - (w - v)
      }
      hx <- split_high(xx)
      hb <- split_high(candidate)
      lx <- xx - hx
      lb <- candidate - hb
      error <- ((hx * hb - product) + hx * lb + lx * hb) + lx * lb
      # Keep the low bits of both subtractions, including observations
      # much smaller than the fitted intercept.
      difference_error <- function(a, b, d) {
        low <- d - a
        (a - (d - low)) - (b + low)
      }
      centred <- outcome - origin
      rest <- centred - product
      reduced <- rest + (difference_error(outcome, origin, centred) +
                         difference_error(centred, product, rest) - error)
      # Keep the original decision unless a departure exceeds four
      # local binary steps both after fitting and against the end points.
      step <- 2^(floor(log2(abs(outcome))) - 50)
      l <- which.min(xx)
      r <- which.max(xx)
      along <- (xx - xx[l]) / (xx[r] - xx[l])
      gap <- reduced - reduced[l] - along * (reduced[r] - reduced[l])
      if (!any(abs(qr.resid(fit$qr, reduced)) > step) ||
          !any(abs(gap) > pmax(step, (1 - along) * step[l] + along * step[r]))) next
      remainder_fit <- reduced
      shift[] <- 0
      shift[1:2] <- c(origin, candidate)
      break
    }
  }
}
adjusted <- any(shift != 0)
if (adjusted) {
  small <- if (is.null(remainder_fit)) outcome - drop(model.matrix(fit) %*% shift) else remainder_fit
  wt <- sqrt(fit$weights)
  fit$coefficients[] <- qr.coef(fit$qr, small * wt) + shift
  fit$residuals[] <- qr.resid(fit$qr, small * wt) / wt
  fit$fitted.values[] <- outcome - fit$residuals
  # Restore the removed contribution to the QR effects used by anova().
  fit$effects[] <- qr.qty(fit$qr, small * wt)
  used <- seq_len(fit$rank)
  fit$effects[used] <- fit$effects[used] +
    drop(qr.R(fit$qr)[used, , drop = FALSE] %*% shift[fit$qr$pivot])
  reach <- 4 * .Machine$double.eps * max(abs(small))
}
if (x0 != 0 && fit$rank == 2L) {
  # Translate both the intercept and its covariance to the original scale.
  fit$coefficients[1L] <- coef(fit)[1L] - x0 * coef(fit)[2L]
  fit$qr$qr[1L, 2L] <- fit$qr$qr[1L, 2L] + x0 * fit$qr$qr[1L, 1L]
  fit$model[[2L]] <- sd_data[[1L]] <- predictors[[1L]]
}
# At extreme scales even a few rounding units may be visible in the report.
# Leave a nonzero residual estimate in place if it can affect six-place output.
perfect <- span == 0 || (all(abs(residuals(fit)) <= reach) && sqrt(deviance(fit)) < 5e-7)
if (perfect || adjusted) {
  fit_summary <- suppressWarnings(summary(fit))
  a <- suppressWarnings(anova(fit))
  if (perfect) {
    fit_summary$r.squared <- if (span == 0) NA_real_ else 1
    fit_summary$adj.r.squared <- if (fit$df.residual > 0) fit_summary$r.squared else NA_real_
  } else {
    if (!is.null(fit_summary$fstatistic) && fit$df.residual > 0) {
      ssreg <- sum(head(a$"Sum Sq", -1))
      ssres <- deviance(fit)
      fit_summary$fstatistic[1] <- (ssreg / (fit$rank - as.integer(intercept))) / (ssres / fit$df.residual)
      fit_summary$r.squared <- ssreg / (ssreg + ssres)
      fit_summary$adj.r.squared <- 1 - (1 - fit_summary$r.squared) * (length(outcome) - as.integer(intercept)) / fit$df.residual
    }
  }
} else {
  fit_summary <- summary(fit)
  a <- anova(fit)
}
if (!perfect) {
  print(fit_summary)
  # Keep small mean squares visible beside a large regression sum of squares.
  cat(attr(a, "heading"), sep = "\n")
  printCoefmat(a, cs.ind = NULL, tst.ind = integer(), zap.ind = integer(),
               has.Pvalue = "Pr(>F)" %in% names(a), na.print = "")
}

# The report's lines to 6 places. The partial correlation r of each predictor is
# its t over root(t squared + residual degrees of freedom); the Durbin-Watson
# statistic is the sum of squared successive residual differences over the
# residual sum of squares. With no residual degrees of freedom (as many rows as
# parameters) R gives NaN for each test, which the report shows as *
six <- function(x) ifelse(is.na(x), "*", formatC(round(x, 6) + 0, digits = 6, format = "f", drop0trailing = TRUE))
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
s <- fit_summary$coefficients
df <- tail(a$Df, 1)
if (perfect) {
  # The test statistic and partial r have zero denominators. A nonzero
  # coefficient has limiting P = 0 only when there are residual degrees of freedom.
  if (span == 0) {
    s[, 1] <- 0
    if (intercept) s[1, 1] <- outcome[1]
  } else {
    size <- apply(abs(model.matrix(fit)), 2, max)[rownames(s)]
    s[abs(s[, 1]) * size <= reach, 1] <- 0
  }
  s[, 3] <- NA_real_
  s[, 4] <- ifelse(df > 0 & s[, 1] != 0, 0, NA_real_)
}
slopes_all <- if (intercept) coef(fit)[-1] else coef(fit)
dropped <- names(predictors)[is.na(slopes_all)]
if (length(dropped)) cat(paste(dropped, collapse = ", "),
    "dropped from the model due to very high correlation with other variable(s) included.\n")
for (i in seq_len(nrow(s))) {
  cat(rownames(s)[i], " b", if (intercept) i - 1 else i, " = ", six(s[i, 1]),
      if (!intercept || i > 1) paste("  r =", six(s[i, 3] / sqrt(s[i, 3]^2 + df))) else "",
      "  t = ", six(s[i, 3]), "  ", pv(s[i, 4]), "\n", sep = "")
}
# ANOVA omits aliased predictors and ends with the residual row.
regression <- head(a, -1)
k <- sum(regression$Df)
ssreg <- sum(regression$"Sum Sq")
if (span == 0) ssreg <- 0
ssres <- if (perfect) 0 else tail(a$"Sum Sq", 1)
cat("Regression", six(ssreg), k, if (k > 0) six(ssreg / k) else "unavailable", "\n")
cat("Residual", six(ssres), df, six(ssres / df), "\n")
cat(if (intercept) "Total (corrected)" else "Total (uncorrected)", six(ssreg + ssres), df + k, "\n")
if (intercept) {
  slopes <- if (nrow(s) > 1) paste("+", six(s[-1, 1]), rownames(s)[-1], collapse = " ") else ""
  cat("outcome =", six(s[1, 1]), slopes, "\n")
} else {
  slopes <- if (nrow(s) > 0) paste("+", six(s[, 1]), rownames(s), collapse = " ") else "0"
  cat("outcome =", slopes, "\n")
}
cat("Root MSE =", six(sqrt(ssres / df)), "\n")
f <- fit_summary$fstatistic
if (!is.null(f) && perfect) f[1] <- if (span > 0 && df > 0) Inf else NA_real_
if (!is.null(f)) cat("F =", if (is.infinite(f[1])) "Infinity" else six(f[1]),
                     " ", pv(pf(f[1], f[2], f[3], lower.tail = FALSE)), "\n")
cat("Multiple correlation coefficient (R) =", six(sqrt(fit_summary$r.squared)), "\n")
cat("R2 =", paste0(six(100 * fit_summary$r.squared), "%"), "\n")
cat("Ra2 =", paste0(six(100 * fit_summary$adj.r.squared), "%"), "\n")
e <- if (perfect) numeric(length(outcome)) else residuals(fit)
cat("Durbin-Watson test statistic =", six(sum(diff(e)^2) / sum(e^2)), "\n")
