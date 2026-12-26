# Funnel plot after a Poisson regression: an independent calculation for the worked example
# (ten invented hospitals, three kinds of ward each; synthetic figures, no real data).
# The model is fitted here by Newton-Raphson and the exact limits are found by summing Poisson probabilities,
# so that nothing is shared with the recipe's glm, qpois and ppois.
hospital <- rep(c("Alder", "Birch", "Cedar", "Elm", "Hazel", "Laurel", "Maple", "Oak", "Rowan", "Willow"), each = 3)
beddays <- c(21400, 12800, 1900, 8200, 5100, 600, 14600, 9300, 1200, 30500, 17900, 3100, 9700, 7600, 4800,
             18300, 10400, 1500, 5300, 2900, 300, 25800, 15200, 2400, 12100, 6700, 900, 16900, 11500, 1700)
infections <- c(18, 23, 8, 11, 11, 4, 15, 21, 9, 61, 49, 23, 11, 15, 29,
                17, 16, 9, 5, 6, 4, 13, 16, 8, 17, 11, 9, 24, 19, 14)
surgical <- rep(c(0, 1, 0), 10)
intensive <- rep(c(0, 0, 1), 10)

# maximum likelihood by Newton-Raphson
design <- cbind(1, surgical, intensive)
beta <- c(log(sum(infections) / sum(beddays)), 0, 0)
for (iteration in 1:100) {
  count <- as.vector(beddays * exp(design %*% beta))
  change <- as.vector(solve(t(design) %*% (design * count), t(design) %*% (infections - count)))
  beta <- beta + change
  if (max(abs(change)) < 1e-13) break
}
count <- as.vector(beddays * exp(design %*% beta))

days <- as.vector(tapply(beddays, hospital, sum))
o <- as.vector(tapply(infections, hospital, sum))
e <- as.vector(tapply(count, hospital, sum))
overall <- 1000 * sum(o) / sum(days)
oe <- o / e
rate <- oe * overall

# Spiegelhalter's interpolated exact limit, from the Poisson probabilities themselves, as a rate
limit <- function(expected, p) {
  k <- 0:(4 * ceiling(expected) + 50)
  probability <- exp(-expected + k * log(expected) - lfactorial(k))
  cumulative <- cumsum(probability)
  r <- which(cumulative >= p)[1]
  overall * max(0, (k[r] - (cumulative[r] - p) / probability[r]) / expected)
}
lower95 <- sapply(e, limit, p = 0.025)
upper95 <- sapply(e, limit, p = 0.975)
lower998 <- sapply(e, limit, p = 0.001)
upper998 <- sapply(e, limit, p = 0.999)
flag <- ifelse(rate > upper998, "above 99.8% limit", ifelse(rate > upper95, "above 95% limit",
        ifelse(rate < lower998, "below 99.8% limit", ifelse(rate < lower95, "below 95% limit", ""))))

six <- function(v) formatC(v, digits = 6, format = "f")
cat("Funnel plot: risk-adjusted rate per 1,000 against expected events\n")
cat("units =", length(o), " events =", sum(o), " expected =", six(sum(e)), " target =", six(overall), "\n")
cat("exposure = ", sum(days), "  overall rate per 1,000 = ", six(overall), "\n", sep = "")
cat("unit, exposure, observed, expected, observed/expected, risk-adjusted rate, 95% limits, 99.8% limits\n")
for (i in seq_along(o))
  cat(sort(unique(hospital))[i], days[i], o[i], six(e[i]), six(oe[i]), six(rate[i]),
      six(lower95[i]), six(upper95[i]), six(lower998[i]), six(upper998[i]), flag[i], "\n")
