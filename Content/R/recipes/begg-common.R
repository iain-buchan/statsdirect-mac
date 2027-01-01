# Kendall's tau uses ranks. Distinguish genuine differences from roundoff
# before standardising an effect and when ranking the two columns.
sd_begg <- function(effect, variance, pooled, pooled_variance, exact = NULL) {
  settle <- function(x, tolerance = NULL) {
    ix <- order(x)
    first <- ix[1L]
    for (j in ix[-1L]) {
      a <- x[first]
      limit <- if (is.null(tolerance)) 1e-12 * max(abs(a), abs(x[j])) else tolerance
      if (abs(x[j] - a) <= limit) x[j] <- a else first <- j
    }
    x
  }
  unavailable <- list(estimate = NA_real_, p.value = NA_real_)
  if (!is.finite(pooled) || !is.finite(pooled_variance) ||
      any(!is.finite(effect) | !is.finite(variance) | variance <= pooled_variance)) return(unavailable)
  scale <- max(abs(effect))
  exponent <- floor(log2(scale))
  if (2^exponent > scale) exponent <- exponent - 1
  reach <- 4 * 2^max(-1074, exponent - 52)
  difference <- effect - pooled
  difference[abs(difference) <= reach] <- 0
  deviation <- settle(difference, reach) / sqrt(variance - pooled_variance)
  if (any(!is.finite(deviation))) return(unavailable)
  # Rank the two columns with the relative tolerance used for Kendall's tau.
  x <- settle(deviation)
  y <- settle(variance)
  if (all(x == x[1]) || all(y == y[1])) return(unavailable)
  if (anyDuplicated(x) || anyDuplicated(y)) exact <- FALSE
  cor.test(x, y, method = "kendall", exact = exact, continuity = TRUE)
}
