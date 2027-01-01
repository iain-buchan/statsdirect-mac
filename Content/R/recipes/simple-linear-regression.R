# StatsDirect recipe: Simple linear regression with its limits, as the help shows it in R.
# From the help's R code (regression_and_correlation/simple_linear.htm); the data and settings above come from the run.
# data: increase, weight
# settings: confidence = gamma
# hand-edited: the confidence level and the data come from the run, as the header says

# Simple linear regression and correlation: the StatsDirect help example (Armitage
# and Berry 1994, birth weight and percentage weight gain of 32 babies) in R

# R's standard regression: the coefficients, their standard errors and t tests
keep <- complete.cases(increase, weight)
increase <- increase[keep]
weight <- weight[keep]
if (!is.null(confidence) && !is.na(confidence) && confidence <= 0) stop("Confidence must be greater than zero.")
if (is.null(confidence) || !is.finite(confidence) || confidence >= 1) confidence <- 0.95
pct <- paste0(100 * confidence, "%")
fit <- lm(increase ~ weight)
# A large common origin can hide the spread of a predictor, and a
# dominant slope can hide the residuals. Work in centred coordinates
# where necessary and return the fit in the original units.
X <- model.matrix(fit)
Y <- model.response(model.frame(fit))
sx <- max(abs(X[, 2L]))
sy <- max(abs(Y))
tiny <- sqrt(.Machine$double.neg.eps)
x0 <- if (diff(range(X[, 2L])) <= tiny * sx) X[1L, 2L] else 0
y0 <- if (x0 != 0 || diff(range(Y)) <= tiny * sy) Y[1L] else 0
# With no spread on either axis, the correlation and its power are
# undefined. A tiny QR residual must not supply a replacement t statistic.
constant_axis <- diff(range(X[, 2L])) == 0 || diff(range(Y)) == 0
if (constant_axis) x0 <- y0 <- 0
prediction_fit <- fit
perfect <- FALSE
scaled <- sy >= 2^-400 && sy < 2^30 && max(abs(residuals(fit))) <= tiny * sy
if (!constant_axis && (x0 != 0 || y0 != 0 || scaled || (sy >= 2^30 && sy <= 2^53))) {
  X[, 2L] <- X[, 2L] - x0
  small <- Y - y0
  Q <- qr(X)
  if (Q$rank == 2L && all(is.finite(small))) {
    shift <- 0
    slope <- unname(qr.coef(Q, small)[2L])
    if (is.finite(slope) && (scaled || sy >= 2^30) && sy <= 2^53 && max(sx, abs(slope)) <= 1e140) {
      xx <- X[, 2L]
      # Remove an intercept with the slope even when either axis crosses zero.
      factor_y <- if (scaled) 2^(49 - floor(log2(sy))) else 1
      for (candidate in unique(c(round(slope * factor_y) / factor_y, slope))) {
        product <- xx * candidate
        origin <- round(mean(range(Y - product)) * factor_y) / factor_y
        if (max(abs((Y - product) - origin)) > tiny * sy) next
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
        centred <- Y - origin
        rest <- centred - product
        reduced <- rest + (difference_error(Y, origin, centred) +
                           difference_error(centred, product, rest) - error)
        if (scaled) {
          # Keep the original decision unless a departure exceeds four
          # local binary steps both after fitting and against the end points.
          step <- 2^(floor(log2(abs(Y))) - 50)
          l <- which.min(xx)
          r <- which.max(xx)
          along <- (xx - xx[l]) / (xx[r] - xx[l])
          gap <- reduced - reduced[l] - along * (reduced[r] - reduced[l])
          if (!any(abs(qr.resid(Q, reduced)) > step) ||
              !any(abs(gap) > pmax(step, (1 - along) * step[l] + along * step[r]))) next
        }
        small <- reduced
        y0 <- origin
        shift <- candidate
        break
      }
    }
    if (x0 != 0 || y0 != 0 || shift != 0) {
      fit$rank <- 2L
      fit$df.residual <- length(Y) - 2L
      fit$qr <- Q
      fit$coefficients[] <- qr.coef(Q, small) + c(y0, shift)
      fit$residuals[] <- qr.resid(Q, small)
      perfect <- max(abs(fit$residuals)) <= 4 * .Machine$double.eps * max(abs(small)) &&
        sqrt(sum(fit$residuals^2)) < 5e-7
      if (perfect) fit$residuals[] <- 0
      fit$fitted.values[] <- Y - fit$residuals
      fit$effects[] <- qr.qty(Q, small)
      fit$effects[1:2] <- fit$effects[1:2] + drop(qr.R(Q) %*% c(y0, shift))
      prediction_fit <- fit
      prediction_fit$model[[2L]] <- X[, 2L]
      fit$coefficients[1L] <- coef(fit)[1L] - x0 * coef(fit)[2L]
      fit$qr$qr[1L, 2L] <- Q$qr[1L, 2L] + x0 * Q$qr[1L, 1L]
    }
  }
}
if (constant_axis) {
  cat("One variable is constant. Correlation, its power and slope tests are unavailable.\n")
} else if (perfect) {
  cat("Exact linear fit. The residual variance is zero.\n")
  print(coef(fit))
} else {
  reported <- summary(fit)
  if (y0 != 0 && !is.null(reported$fstatistic) && df.residual(fit) > 0L) {
    # Keep the model test on the same scale as the slope test.
    f <- reported$coefficients[2L, 3L]^2
    reported$fstatistic[1L] <- f
    reported$r.squared <- 1 - df.residual(fit) / (df.residual(fit) + f)
    reported$adj.r.squared <- 1 - (length(Y) - 1) / (df.residual(fit) + f)
  }
  print(reported)
  print(confint(fit, level = confidence))
}

# R's correlation test gives r, its Fisher z interval, t and the two sided P
ct <- if (length(weight) > 2) cor.test(weight, increase, conf.level = confidence) else
  list(estimate = cor(weight, increase))   # with two points r is 1 or -1, and there is nothing to test
# For a correlation that rounds to one in magnitude use the equivalent
# slope t statistic and obtain Fisher's z without subtracting r from one.
fisher_z <- atanh(ct$estimate)
if (perfect) {
  ct$statistic <- ct$p.value <- ct$conf.int <- NULL
  ct$estimate[] <- sign(coef(fit)[2L])
  print(ct$estimate)
} else {
  if (!constant_axis && length(weight) > 2L && fit$rank == 2L && (x0 != 0 || y0 != 0 ||
      isTRUE(abs(ct$estimate) > 1 - sqrt(.Machine$double.eps)))) {
    t_value <- reported$coefficients[2L, 3L]
    if (is.finite(t_value)) {
      ct$statistic[] <- t_value
      ct$p.value <- 2 * pt(-abs(t_value), ct$parameter)
      fisher_z <- asinh(t_value / sqrt(ct$parameter))
      ct$estimate[] <- tanh(fisher_z)
      if (length(weight) > 3L)
        ct$conf.int[] <- tanh(fisher_z + c(-1, 1) * qnorm((1 + confidence)/2) / sqrt(length(weight) - 3))
    }
  }
  print(ct)
}

# The report's lines to 6 places
six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
b <- if (length(unique(weight)) > 1) coef(fit) else c(NA, NA)   # no line can be given when the predictor has one value
n <- length(weight)
if (!exists("increase_title")) increase_title <- "increase"
if (!exists("weight_title")) weight_title <- "weight"
cat("Equation:", increase_title, "=", six(b[2]), weight_title, if (isTRUE(b[1] < 0)) "-" else "+", six(abs(b[1])), "\n")
# no limits can be given when either variable has one value throughout
limits <- if (!perfect && !constant_axis) confint(fit, level = confidence)[2, ] else c(NA, NA)
cat(pct, "CI for population value of slope =", six(limits[1]), "to", six(limits[2]), "\n")
cat("R squared =", six(ct$estimate^2), "\n")

# Power of the test of r at the selected significance level: Fisher's z is about normal with
# standard deviation 1 / root(n - 3), so the power against zero is the two tails
# beyond the critical points
z <- abs(fisher_z) * sqrt(n - 3)
alpha <- 1 - confidence
critical <- qnorm(1 - alpha / 2)
power <- if (perfect) NA_real_ else pnorm(z - critical) + pnorm(-z - critical)
power_shown <- if (is.na(power)) "*" else if (power > 0.9999) "> 99.99%" else if (power < 0.0001) "< 0.01%" else sprintf("= %.2f%%", 100 * power)
cat(sprintf("Power (for %g%% significance)", 100 * alpha), power_shown, "\n")
