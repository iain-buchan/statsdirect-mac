# StatsDirect recipe: Universal R agreement coefficient, as the help shows it in R.
# From the help's R code (agreement/universal_agreement.htm); the data and settings above come from the run.
# data: measurement = data, observer = raters, object = objects, dimension = categories
# settings: reference = reference

if (is.null(dimension)) dimension <- rep(1, length(measurement))
n <- length(unique(object))    # objects
b <- length(unique(observer))   # raters
# Universal agreement R: the StatsDirect help example (Mielke and Berry 2007, five
# objects measured by three observers in three dimensions; the test workbook's
# Agreement worksheet columns Measurement, Object, Observer and Dimension) in R

# Each observer's measurements of each object as a point in three dimensions, and the
# distance between every two such points
x <- array(NA, c(n, b, length(unique(dimension))))
x[cbind(match(object, unique(object)), match(observer, unique(observer)), match(dimension, unique(dimension)))] <- measurement
# Keep the dimensions on the same scale, including when units are very large
# or very small. Translation by the first point does not change the distances.
stopifnot(n >= 2, b >= 2, all(is.finite(x)))
unit <- max(abs(x))
if (unit > .Machine$double.xmax / 2) {
  # Even a difference can overflow for finite values of opposite sign.
  x <- x / unit
  x <- sweep(x, 3, x[1, 1, ], "-")
} else {
  x <- sweep(x, 3, x[1, 1, ], "-")
  unit <- max(abs(x))
  if (unit == 0) unit <- 1
  x <- x / unit
}
restore <- function(value, squared=FALSE) {
  restored <- value * unit
  if (squared) restored <- restored * unit
  if (!is.finite(restored) || (value != 0 && restored == 0)) NA_real_ else restored
}

# For each pair of observers, d[i,j] is their distance on objects i and j.
# Under independent random permutations, the mean diagonal has expectation
# mean(d). Subtracting the row and column means and adding the grand mean
# leaves a matrix with zero margins. Its sums of squares and cubes give the
# exact second and third central moments over all permutations. This avoids
# forming a table of (n!)^(b-1) arrangements.
pair <- matrix(vector("list", b^2), b, b)
for (r in 1:(b-1)) for (s in (r+1):b) {
  d <- matrix(0, n, n)
  for (j in seq_len(dim(x)[3])) d <- d + outer(x[, r, j], x[, s, j], "-")^2
  d <- sqrt(d)
  z <- sweep(d - rowMeans(d), 2, colMeans(d) - mean(d), "-")
  if (max(abs(z)) <= 32 * .Machine$double.eps * max(d)) z[] <- 0
  pair[[r, s]] <- list(observed=mean(diag(d)), expected=mean(d), z=z,
    variance=sum(z^2) / (n^2 * (n-1)),
    third=if (n == 2) 0 else sum(z^3) / (n^2 * (n-1) * (n-2)))
}

# The P value refers delta, standardised by its mean and variance, to the Pearson type
# III distribution with the same skewness, which is a gamma distribution
six <- function(x) {
  if (!is.finite(x)) return("*")
  if (x != 0 && (abs(x) < 1e-6 || abs(x) >= 1e15)) return(formatC(x, digits = 6, format = "e"))
  formatC(x, digits = 6, format = "f", drop0trailing = TRUE)
}
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
p_type3 <- function(t, skew) {
  if (abs(skew) < 1e-7) return(pnorm(t))
  r <- 2 / abs(skew)
  if (skew > 0) pgamma(t + r, shape = r^2, rate = r) else
    pgamma(r - t, shape = r^2, rate = r, lower.tail = FALSE)
}
report <- function(pairs, average, reference) {
  observed <- mu <- v <- third <- 0
  for (i in seq_len(ncol(pairs))) {
    p <- pair[[min(pairs[, i]), max(pairs[, i])]]
    observed <- observed + p$observed
    mu <- mu + p$expected
    v <- v + p$variance
    third <- third + p$third
  }
  # Pair covariances vanish. A mixed third moment survives only for the
  # three pairs joining three observers. Such a triangle contributes in
  # six orders. There are no triangles when comparing with a standard.
  if (average && b >= 3) for (r in 1:(b-2)) for (s in (r+1):(b-1)) for (j in (s+1):b) {
    triangle <- sum(pair[[r, s]]$z * tcrossprod(pair[[r, j]]$z, pair[[s, j]]$z))
    third <- third + 6 * triangle / (n^3 * (n-1)^2)
  }
  factor <- if (average) ncol(pairs) else 1
  skew <- if (v > 0) third / v^1.5 else NA_real_
  agreement <- if (mu > 0) 1 - observed / mu else NA_real_
  probability <- if (v > 1e-12 * mu^2) p_type3((observed - mu) / sqrt(v), skew) else 1
  observed <- restore(observed / factor)
  mu <- restore(mu / factor)
  v <- restore(v / factor^2, TRUE)
  cat("Reference standard:", reference, "\n")
  cat("Observed (realised) delta:", six(observed), "\n")
  cat("Expected (mean) delta:", six(mu), "\n")
  cat("Variance of delta:", six(v), "\n")
  cat("Skewness of delta:", six(skew), "\n")
  cat("Agreement coefficient R:", six(agreement), "\n")
  # when every arrangement of the measurements gives the same delta, as when all of them are equal but one, P is 1
  cat("Significance:", pv(probability), "\n")
  invisible(c(delta=observed, edel=mu, vardel=v, skewdel=skew, R=agreement, p=probability))
}
cat("Number of measurements:", length(measurement), " observers:", b, " objects:", n,
    " dimensions:", length(unique(dimension)), "\n")
overall <- report(combn(b, 2), TRUE, "None")

# With observer 1 as the reference standard, delta is the sum over the other observers
# of their mean distance from the reference
if (!is.null(reference)) {
  # Use the selected label from the report. For older records, the marks
  # are in alphabetical order of observer names.
  if (!exists("reference_name", inherits = FALSE) || is.null(reference_name))
    reference_name <- sort(unique(as.character(observer)))[which(unlist(reference))[1]]
  ref <- match(reference_name, as.character(unique(observer)))
  stopifnot(!is.na(ref))
  standard <- report(rbind(ref, setdiff(1:b, ref)), FALSE, paste("Observer", reference_name))
}
