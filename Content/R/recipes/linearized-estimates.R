# StatsDirect recipe: the selected linearized regression model.
# data: kwh = y, size = x
# settings: model = model
# hand-edited: fit only the selected model from its original complete pairs.

model <- as.integer(model)
if (length(model) != 1L || is.na(model) || !model %in% 0:2) stop("The saved linearized regression has no valid model choice.")
keep <- is.finite(kwh) & is.finite(size)
kwh <- kwh[keep]; size <- size[keep]
model_name <- c("Exponential", "Geometric / power", "Hyperbolic")[model + 1L]
cat("Selected model:", model_name, "\n")
if (length(kwh) < 3L) {
  linearized_result <- c(a = NA_real_, b = NA_real_, r = NA_real_, se = NA_real_)
  cat("Regression not fitted. At least three complete pairs are needed.\n")
  cat("A = *  B = *  r = *  standard error = *\n")
} else {
  if (model %in% 0:1 && any(kwh <= 0)) stop("The selected model requires positive Y values.")
  if (model == 1L && any(size <= 0)) stop("The power model requires positive X values.")
  if (model == 2L && (any(size == 0) || any(kwh == 0))) stop("The hyperbolic model requires nonzero X and Y values.")
  transformed_y <- if (model == 2L) 1 / kwh else log(kwh)
  transformed_x <- if (model == 0L) size else if (model == 1L) log(size) else 1 / size
  fit <- lm(transformed_y ~ transformed_x)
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
  prediction_fit <- fit
  perfect <- FALSE
  scaled <- sy >= 2^-400 && sy < 2^30 && max(abs(residuals(fit))) <= tiny * sy
  if (diff(range(Y)) > 0 && (x0 != 0 || y0 != 0 || scaled || (sy >= 2^30 && sy <= 2^53))) {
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
  a <- if (model == 2L) unname(coef(fit)[2L]) else exp(unname(coef(fit)[1L]))
  b <- if (model == 2L) unname(coef(fit)[1L]) else unname(coef(fit)[2L])
  linearized_result <- c(a = a, b = b, r = cor(transformed_x, transformed_y), se = summary(fit)$sigma)
  if (perfect) print(coef(fit)) else print(summary(fit))
  print(linearized_result)
}
