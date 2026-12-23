# Funnel plot after a logistic regression: an independent calculation for the worked example
# (eight invented hospitals, four risk groups each; synthetic figures, no real data).
# The model is fitted here by Newton-Raphson and the exact limits are found by summing binomial probabilities,
# so that nothing is shared with the recipe's glm, qbinom and pbinom.
hospital <- rep(c("Ashby", "Brook", "Calder", "Dene", "Eskdale", "Firth", "Garth", "Holme"), each = 4)
operations <- c(160, 120, 80, 40, 80, 48, 24, 8, 270, 270, 225, 135, 8, 16, 24, 32,
                96, 72, 48, 24, 210, 180, 120, 90, 60, 30, 18, 12, 144, 96, 48, 32)
deaths <- c(6, 11, 9, 9, 3, 5, 3, 2, 10, 23, 23, 30, 0, 1, 3, 7,
            3, 6, 5, 5, 14, 29, 23, 36, 1, 1, 1, 1, 3, 5, 3, 4)
older <- rep(c(0, 1, 0, 1), 8)
urgent <- rep(c(0, 0, 1, 1), 8)

# maximum likelihood by Newton-Raphson
design <- cbind(1, older, urgent)
beta <- c(0, 0, 0)
for (iteration in 1:100) {
  probability <- as.vector(1 / (1 + exp(-design %*% beta)))
  information <- t(design) %*% (design * (operations * probability * (1 - probability)))
  change <- as.vector(solve(information, t(design) %*% (deaths - operations * probability)))
  beta <- beta + change
  if (max(abs(change)) < 1e-13) break
}
probability <- as.vector(1 / (1 + exp(-design %*% beta)))

n <- as.vector(tapply(operations, hospital, sum))
o <- as.vector(tapply(deaths, hospital, sum))
e <- as.vector(tapply(operations * probability, hospital, sum))
overall <- sum(o) / sum(n)
oe <- o / e
rap <- oe * overall

# Spiegelhalter's interpolated exact limit, from the binomial probabilities themselves
limit <- function(size, p) {
  k <- 0:size
  cumulative <- cumsum(exp(lchoose(size, k) + k * log(overall) + (size - k) * log(1 - overall)))
  r <- which(cumulative >= p)[1] - 1
  point <- cumulative[r + 1] - if (r > 0) cumulative[r] else 0
  min(1, max(0, (r - (cumulative[r + 1] - p) / point) / size))
}
lower95 <- sapply(n, limit, p = 0.025)
upper95 <- sapply(n, limit, p = 0.975)
lower998 <- sapply(n, limit, p = 0.001)
upper998 <- sapply(n, limit, p = 0.999)
flag <- ifelse(rap > upper998, "above 99.8% limit", ifelse(rap > upper95, "above 95% limit",
        ifelse(rap < lower998, "below 99.8% limit", ifelse(rap < lower95, "below 95% limit", ""))))

six <- function(v) formatC(v, digits = 6, format = "f")
cat("Funnel plot: risk-adjusted proportion against number of cases\n")
cat("units =", length(n), " cases =", sum(n), " events =", sum(o), " expected =", six(sum(e)), "\n")
cat("overall proportion =", six(overall), " target =", six(overall), "\n")
cat("unit, cases, observed, expected, observed/expected, risk-adjusted proportion, 95% limits, 99.8% limits\n")
for (i in seq_along(n))
  cat(sort(unique(hospital))[i], n[i], o[i], six(e[i]), six(oe[i]), six(rap[i]),
      six(lower95[i]), six(upper95[i]), six(lower998[i]), six(upper998[i]), flag[i], "\n")
