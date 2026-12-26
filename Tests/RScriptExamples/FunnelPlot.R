# Funnel plot of proportions: an independent calculation for the worked example
# (eight invented hospitals, four risk groups each; synthetic figures, no real data).
# The exact limits are found by summing binomial probabilities, so that nothing is shared with the recipe's qbinom and pbinom.
hospital <- rep(c("Ashby", "Brook", "Calder", "Dene", "Eskdale", "Firth", "Garth", "Holme"), each = 4)
operations <- c(160, 120, 80, 40, 80, 48, 24, 8, 270, 270, 225, 135, 8, 16, 24, 32,
                96, 72, 48, 24, 210, 180, 120, 90, 60, 30, 18, 12, 144, 96, 48, 32)
deaths <- c(6, 11, 9, 9, 3, 5, 3, 2, 10, 23, 23, 30, 0, 1, 3, 7,
            3, 6, 5, 5, 14, 29, 23, 36, 1, 1, 1, 1, 3, 5, 3, 4)
n <- as.vector(rowsum(operations, hospital))
o <- as.vector(rowsum(deaths, hospital))
p <- o / n
overall <- sum(o) / sum(n)

# Spiegelhalter's interpolated exact limit, from the binomial probabilities themselves
limit <- function(size, at) {
  k <- 0:size
  cumulative <- cumsum(exp(lchoose(size, k) + k * log(overall) + (size - k) * log(1 - overall)))
  r <- which(cumulative >= at)[1] - 1
  point <- cumulative[r + 1] - if (r > 0) cumulative[r] else 0
  min(1, max(0, (r - (cumulative[r + 1] - at) / point) / size))
}
lower95 <- sapply(n, limit, at = 0.025)
upper95 <- sapply(n, limit, at = 0.975)
lower998 <- sapply(n, limit, at = 0.001)
upper998 <- sapply(n, limit, at = 0.999)

# A unit is outside a limit where so many events, or so few, have a probability below 2.5% (95%) or 0.1% (99.8%)
chance <- function(size, counts) sum(exp(lchoose(size, counts) + counts * log(overall) + (size - counts) * log(1 - overall)))
many <- mapply(function(size, count) chance(size, count:size), n, o)
few <- mapply(function(size, count) chance(size, 0:count), n, o)
flag <- ifelse(many < 0.001, "above 99.8% limit", ifelse(many < 0.025, "above 95% limit",
        ifelse(few < 0.001, "below 99.8% limit", ifelse(few < 0.025, "below 95% limit", ""))))

six <- function(v) formatC(v, digits = 6, format = "f")
cat("Funnel plot of proportions\n")
cat("units =", length(n), " cases =", sum(n), " events =", sum(o), "\n")
cat("overall proportion =", six(overall), " target =", six(overall), "\n")
cat("unit, cases, events, proportion, 95% limits, 99.8% limits\n")
for (i in seq_along(n))
  cat(sort(unique(hospital))[i], n[i], o[i], six(p[i]), six(lower95[i]), six(upper95[i]), six(lower998[i]), six(upper998[i]), flag[i], "\n")
