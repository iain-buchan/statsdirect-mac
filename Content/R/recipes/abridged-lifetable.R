# StatsDirect recipe: Abridged life table, as the help shows it in R.
# From the help's R code (survival_analysis/abridged_life_table.htm); the data and settings above come from the run.
# data: n = intervals, P = population, D = deaths, a = fractions, u = weights
# settings: confidence = gamma

if (is.null(a)) { a <- rep(0.5, length(n)); if (n[1] <= 1) a[1] <- 0.1; if (length(n) > 1 && n[2] <= 5) a[2] <- 0.4 }
# Abridged life table: the StatsDirect help example (Chiang 1984, p. 141, the total
# population of California in 1970; the test workbook's Survival worksheet columns
# Interval, Population, Deaths and Fraction a) in R
pct <- paste0(100 * confidence, "%")
w <- length(P)                          # the number of intervals, the last open
x <- c(0, cumsum(n))                    # the age at the start of each interval
label <- c(paste(x[1], "to", x[2]), paste(x[2:(w - 1)], "to", x[3:w] - 1),
           paste(x[w], "up"))

# Base R has no current life table function, so the table is built by the formulae
# above: the death rate M, the probability of dying q in each interval (1 in the
# open last interval), then a cohort of 100000 followed through the intervals
M <- D / P
q <- c(n * M[-w] / (1 + (1 - a) * n * M[-w]), 1)
l <- 100000 * cumprod(c(1, 1 - q[-w]))  # living at the start of each interval
d <- l * q                              # dying in each interval
L <- c(n * (l[-w] - d[-w]) + a * n * d[-w], l[w] / M[w])  # years lived in interval
Tx <- rev(cumsum(rev(L)))               # years lived beyond the start of interval
e <- Tx / l                             # expectation of life at the start

# Chiang's variances: of q from the deaths, of e by accumulating the variances of
# the survival proportions from the last closed interval back to the first
z <- qnorm((1 + confidence) / 2)
vq <- q^2 * (1 - q) / D
b <- (1 - a) * n + e[-1]
ve <- rev(cumsum(rev(l[-w]^2 * b^2 * vq[-w]))) / l[-w]^2

six <- function(x) formatC(x, digits = 6, format = "f", drop0trailing = TRUE)
whole <- function(x) formatC(round(x), format = "d")  # the cohort counts, as integers
ci <- function(est, se) paste(six(est - z * se), "to", six(est + z * se))
cat("Interval  Population  Deaths  Death rate\n")
for (i in 1:w) cat(label[i], P[i], D[i], six(M[i]), "\n")
cat("Interval  Probability of dying [qx]  SE of qx", pct, "CI for qx\n")
for (i in 1:(w - 1)) cat(label[i], six(q[i]), six(sqrt(vq[i])), ci(q[i], sqrt(vq[i])),
                         "\n")
cat(label[w], q[w], "* * to *\n")
cat("Interval  Living at start [lx]  Dying [dx]  Fraction of last interval of life",
    "[ax]\n")
for (i in 1:(w - 1)) cat(label[i], whole(l[i]), whole(d[i]), six(a[i]), "\n")
cat(label[w], whole(l[w]), whole(d[w]), "*\n")
cat("Interval  Years in interval [Lx]  Years beyond start of interval [Tx]\n")
for (i in 1:w) cat(label[i], whole(L[i]), whole(Tx[i]), "\n")
cat("Interval  Expectation of life [ex]  SE of ex", pct, "CI for ex\n")
for (i in 1:(w - 1)) cat(label[i], six(e[i]), six(sqrt(ve[i])), ci(e[i], sqrt(ve[i])),
                         "\n")
cat(label[w], six(e[w]), "* * to *\n")
if (!is.null(u)) {   # utility weights: the years in each interval weighted, and the adjusted expectation of life at the start of each
  Tu <- rev(cumsum(rev(u * L)))
  cat("Interval  Weighted years [uLx]  Adjusted expectation of life\n")
  for (i in 1:w) cat(label[i], whole(u[i] * L[i]), six(Tu[i] / l[i]), "\n")
}

# The median: the age at which the cohort has fallen to 50000, by linear
# interpolation within the interval where that happens (75 to 79 here; if the
# cohort never falls that far the median lies beyond the start of the last interval)
median_age <- function(l) {
  i <- which(l <= 50000)[1]
  if (is.na(i)) return(Inf)
  x[i - 1] + n[i - 1] * (l[i - 1] - 50000) / (l[i - 1] - l[i])
}
med <- median_age(l)

# Monte Carlo limits for the median and the expectation of life at birth: the
# deaths in each interval are drawn from a Poisson distribution with the observed
# count as its mean and the table is rebuilt (the same steps again, compactly)
# 20000 times; the limits are the 2.5th and 97.5th percentiles of the simulated
# values, so they vary a little between runs
lifetable <- function(D) {
  M <- D / P
  q <- c(n * M[-w] / (1 + (1 - a) * n * M[-w]), 1)
  l <- 100000 * cumprod(c(1, 1 - q[-w]))
  L <- c(n * (l[-w] - l[-w] * q[-w]) + a * n * l[-w] * q[-w], l[w] / M[w])
  c(e0 = sum(L) / l[1], median = median_age(l))
}
set.seed(1)
sim <- replicate(20000, lifetable(rpois(w, D)))
limit <- function(value, median) {
  if (median && isTRUE(value == Inf)) paste("more than", x[w]) else
    if (is.finite(value)) six(value) else "*"
}
mc <- function(v, median = FALSE) {
  # A median beyond the last closed interval is a high observation. Excluding
  # it from the simulation would bias the interval downwards.
  if (anyNA(v)) return("* to *")
  limits <- quantile(v, (1 + c(-1, 1) * confidence) / 2)
  paste(limit(limits[1], median), "to", limit(limits[2], median))
}
if (any(!is.finite(sim))) cat("Some simulated lifetimes extend beyond the table. Unavailable limits are shown as *.\n")
cat("Median expectation of life (age at which half of original cohort survives) =",
    limit(med, TRUE), "\n")
cat(pct, "CI by Monte Carlo (20000) simulation =", mc(sim["median", ], TRUE), "\n")
cat("Expectation of life at birth =", six(e[1]), "\n")
cat(pct, "CI by Chiang variance estimate =", ci(e[1], sqrt(ve[1])), "\n")
cat(pct, "CI by Monte Carlo (20000) simulation =", mc(sim["e0", ]), "\n")