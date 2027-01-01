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
# Even a low degree may lose rank for a narrowly spaced predictor.
# A power-of-two divisor keeps its translated spacings exact.
width <- diff(range(size))
narrow <- width > 0 && width <= sqrt(.Machine$double.neg.eps) * max(abs(size))
if ((degree > 5 || narrow) && length(unique(size)) > degree) {
  middle <- if (narrow) min(size) else mean(range(size))
  half <- if (narrow) 2^floor(log2(width)) else width / 2
  fit <- eval(bquote(lm(kwh ~ poly((size - .(middle)) / .(half), .(degree), raw = TRUE))))
  for (j in 0:degree) for (i in 0:j) to_size[i + 1, j + 1] <- choose(j, i) * (-middle)^(j - i) / half^j
}
span <- diff(range(kwh))
constant <- span == 0
reach <- 8 * .Machine$double.eps * span
# A large common baseline or fitted trend can mask small, real
# residuals. Remove a design component, then reuse the same pivoted QR
# decomposition on the remainder. Try an exact whole-number trend first.
remainder_fit <- NULL
shift <- numeric(length(coef(fit)))
if (span > 0 && abs(kwh[1]) * sqrt(.Machine$double.eps) > span) {
  shift[1] <- kwh[1]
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
        max(abs(kwh - drop(design %*% lead))) < span / 32)
      shift[] <- lead
  }
  # The units of a predictor may prevent a small remainder with integer
  # products. When one term dominates, recover its rounding error by
  # splitting both factors (Dekker) before subtracting from the response.
  scale_y <- max(abs(kwh))
  if (scale_y >= 1e8 && scale_y <= 2^53 &&
      max(abs(kwh - drop(design %*% shift))) > 32 * .Machine$double.eps * scale_y) {
    split_high <- function(x) {
      z <- (2^27 + 1) * x
      z - (z - x)
    }
    for (h in which(is.finite(coef(fit)) & coef(fit) != 0)) {
      xh <- design[, h]
      bh <- unname(coef(fit)[h])
      if (max(abs(xh), abs(bh)) > 1e140) next
      product <- xh * bh
      residual <- kwh - product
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
  if (degree == 2 && fit$rank == 3L &&
      scale_y >= 2^-400 && scale_y < 2^30 && max(abs(design[, 2L]), abs(coef(fit)[2L])) <= 1e140) {
    xx <- design[, 2L]
    slope <- unname(coef(fit)[2L])
    factor_y <- 2^(49 - floor(log2(scale_y)))
    for (candidate in unique(c(round(slope * factor_y) / factor_y, slope))) {
      product <- xx * candidate
      origin <- round(mean(range(kwh - product)) * factor_y) / factor_y
      if (max(abs((kwh - product) - origin)) > sqrt(.Machine$double.neg.eps) * scale_y) next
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
      centred <- kwh - origin
      rest <- centred - product
      reduced <- rest + (difference_error(kwh, origin, centred) +
                         difference_error(centred, product, rest) - error)
      # Keep the original decision unless a departure exceeds four
      # local binary steps both after fitting and against the end points.
      step <- 2^(floor(log2(abs(kwh))) - 50)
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
  small <- if (is.null(remainder_fit)) kwh - drop(model.matrix(fit) %*% shift) else remainder_fit
  wt <- 1
  fit$coefficients[] <- qr.coef(fit$qr, small * wt) + shift
  fit$residuals[] <- qr.resid(fit$qr, small * wt) / wt
  fit$fitted.values[] <- kwh - fit$residuals
  # Restore the removed contribution to the QR effects used by anova().
  fit$effects[] <- qr.qty(fit$qr, small * wt)
  used <- seq_len(fit$rank)
  fit$effects[used] <- fit$effects[used] +
    drop(qr.R(fit$qr)[used, , drop = FALSE] %*% shift[fit$qr$pivot])
  reach <- 8 * .Machine$double.eps * max(abs(small))
}
# At extreme scales even a few rounding units may be visible in the report.
# Leave a nonzero residual estimate in place if it can affect six-place output.
perfect <- constant || (max(abs(residuals(fit))) <= reach && sqrt(deviance(fit)) < 5e-7)


# The report's lines to 6 places, as for multiple linear regression. With no
# residual degrees of freedom (as many points as coefficients: a quadratic through
# 3 points) R gives NaN for each test, which the report shows as *
six <- function(x) ifelse(is.na(x), "*", formatC(round(x, 6) + 0, digits = 6, format = "f", drop0trailing = TRUE))
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
fit_summary <- if (perfect || adjusted) suppressWarnings(summary(fit)) else summary(fit)
if (adjusted && !perfect && fit$rank > 1 && fit$df.residual > 0) {
  ssreg <- sum(fit$effects[2:fit$rank]^2)
  ssres <- deviance(fit)
  fit_summary$fstatistic[1] <- (ssreg / (fit$rank - 1)) / (ssres / fit$df.residual)
  fit_summary$r.squared <- ssreg / (ssreg + ssres)
  fit_summary$adj.r.squared <- 1 - (1 - fit_summary$r.squared) * (length(kwh) - 1) / fit$df.residual
}
if (!perfect) print(fit_summary)
if (perfect) fit_summary$r.squared <- if (constant) NA_real_ else 1
if (perfect) fit_summary$adj.r.squared <- if (fit$df.residual > 0) fit_summary$r.squared else NA_real_
s <- fit_summary$coefficients
df <- fit$df.residual
axis_name <- "x"
if ((half != 1 || middle != 0) && fit$rank < degree + 1) {
  # The original powers are not all estimable. Keep the fitted terms in
  # their centred basis rather than transforming a partial covariance.
  axis_name <- "z"
  cat("Reduced model in centred powers, z = (x - (", middle, ")) / ", half, "\n", sep = "")
} else if (half != 1 || middle != 0) {   # the coefficients of the powers of the size, with their standard errors, t and P
  b_size <- drop(to_size %*% coef(fit))
  se_size <- if (df > 0) sqrt(diag(to_size %*% fit_summary$cov.unscaled %*% t(to_size))) * fit_summary$sigma else NA
  s <- cbind(b_size, se_size, b_size / se_size, 2 * pt(-abs(b_size / se_size), max(df, 1)))
}
lab <- c("Intercept", axis_name, paste0(axis_name, "^", seq_len(degree)[-1]))
# With fewer distinct sizes than coefficients some powers cannot be estimated: R gives
# them NA and leaves their rows out of the summary, and the report drops them with
# this warning. What follows is then the polynomial of the powers that are left
kept <- which(!is.na(coef(fit)))
terms <- length(kept) - 1
if (terms < degree) cat(paste(lab[-kept], collapse = ", "),
    "dropped from the model due to very high correlation with other variable(s) included.\n")
lab <- lab[kept]
if (perfect) {
  # A lower degree may already reproduce every point. Back-transforming
  # numerical dust from redundant high powers can give spurious nonzero terms.
  if (constant) {
    s[, 1] <- 0
    s[1, 1] <- kwh[1]
  } else if (terms == degree && degree > 1) {
    design <- model.matrix(fit)
    for (d in seq_len(degree - 1)) {
      lower <- lm.fit(design[, seq_len(d + 1), drop = FALSE], if (!adjusted) kwh else small)
      if (max(abs(lower$residuals)) <= reach) {
        candidate <- c(lower$coefficients, rep(0, degree - d))
        candidate <- candidate + shift
        s[, 1] <- drop(to_size %*% candidate)
        break
      }
    }
  }
  coordinates <- if (axis_name == "z") (size - middle) / half else size
  s[abs(s[, 1]) * apply(abs(outer(coordinates, 0:degree, "^")), 2, max)[kept] <= reach, 1] <- 0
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
ssreg <- if (constant) 0 else sum(head(a$"Sum Sq", -1))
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
curve_area <- if (narrow && middle == min(size)) {
  orders <- seq_along(b)
  half * sum(b * (width / half)^orders / orders)
} else if (min(size) == max(size)) 0 else
  integrate(function(x) sapply((x - middle) / half, function(z) sum(b * z^(0:degree))), min(size), max(size), rel.tol = 1e-10)$value
cat("AUC (polynomial function) =", six(curve_area), "\n")
trapezia <- sum(diff(size) * (head(kwh, -1) + tail(kwh, -1)) / 2)
cat("AUC (by trapezoidal rule) =", six(trapezia), "\n")
