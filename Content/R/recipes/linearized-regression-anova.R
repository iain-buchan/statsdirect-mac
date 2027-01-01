# StatsDirect recipe: ANOVA on the selected linearized scale.
# data: y = y, x = x
# settings: model = model
# hand-edited: use only the selected transformation.

model <- as.integer(model)
if (length(model) != 1L || is.na(model) || !model %in% 0:2) stop("The saved result has no valid linearized model choice.")
keep <- is.finite(x) & is.finite(y)
x <- x[keep]; y <- y[keep]
if (model %in% 0:1 && any(y <= 0)) stop("The selected model requires positive Y values.")
if (model == 1L && any(x <= 0)) stop("The power model requires positive X values.")
if (model == 2L && (any(x == 0) || any(y == 0))) stop("The hyperbolic model requires nonzero X and Y values.")
y <- if (model == 2L) 1 / y else log(y)
x <- if (model == 0L) x else if (model == 1L) log(x) else 1 / x
keep <- is.finite(x) & is.finite(y)
x <- x[keep]; y <- y[keep]
fit <- lm(y ~ x)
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
table <- anova(fit)
regression_anova <- c(reg_sum = table[1L, "Sum Sq"], res_sum = table[2L, "Sum Sq"],
  tot_sum = sum(((y - y0) - mean(y - y0))^2), reg_df = 1, res_df = df.residual(fit), tot_df = length(y) - 1,
  f = table[1L, "F value"], p = table[1L, "Pr(>F)"], r = table[1L, "Sum Sq"] / sum(table[["Sum Sq"]]), mse = summary(fit)$sigma)
cat(attr(table, "heading"), sep = "\n")
printCoefmat(table, cs.ind = NULL, tst.ind = integer(), zap.ind = integer(),
             has.Pvalue = "Pr(>F)" %in% names(table), na.print = "")
print(regression_anova)
