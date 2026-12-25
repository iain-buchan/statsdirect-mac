# StatsDirect recipe: generalised Cochran-Mantel-Haenszel tests of an r by c table in strata.
# The data and settings above come from the run.
# settings: row_scores = values1, column_scores = values2

# Generalised Cochran-Mantel-Haenszel tests (Landis, Heyman and Koch 1978). In each stratum
# the counts have, with the totals of their rows and columns given and no association,
# known expectations and covariances. The differences between the counts and what is
# expected are added over the strata, and so are the covariances
row_scores <- if (is.null(row_scores)) seq_len(nrow(counts)) else unlist(row_scores)
column_scores <- if (is.null(column_scores)) seq_len(ncol(counts)) else unlist(column_scores)
# A common unit preserves the relative contributions of different strata.
# The local origin is an occupied category, so a constant margin contributes zero.
scaled <- function(scores, used) {
  scores[!used] <- 0
  largest <- max(abs(scores))
  if (largest == 0) return(scores)
  scores / 2^min(1023, floor(log2(largest)))
}
cmh <- function(kind) {
  # A score confined to a fixed margin carries no information. In particular
  # its magnitude cannot set the scale of the varying scores in other strata.
  rows <- if (kind == "ordinal") row_scores else seq_len(nrow(counts))
  cols <- if (kind == "nominal") seq_len(ncol(counts)) else column_scores
  used_r <- rep(FALSE, length(rows))
  used_c <- rep(FALSE, length(cols))
  keep_strata <- logical(dim(counts)[3])
  for (k in seq_along(keep_strata)) {
    r <- rowSums(counts[, , k]) > 0
    cc <- colSums(counts[, , k]) > 0
    if (length(unique(rows[r])) < 2L || length(unique(cols[cc])) < 2L) next
    used_r <- used_r | r
    used_c <- used_c | cc
    keep_strata[k] <- TRUE
  }
  a <- scaled(rows, used_r)
  b <- scaled(cols, used_c)
  difference <- 0
  covariance <- 0
  for (k in which(keep_strata)) {
    x <- counts[, , k]
    n <- sum(x)
    if (n < 2) next                       # a stratum of one person, or of none, adds nothing
    p <- rowSums(x) / n
    q <- colSums(x) / n
    if (sum(p > 0) < 2 || sum(q > 0) < 2) next
    u <- a - a[which(p > 0)[1]]
    w <- b - b[which(q > 0)[1]]
    contrast <- switch(kind, ordinal = t(w) %x% t(u), means = t(w) %x% each_row,
                      nominal = each_column %x% each_row)
    v <- n^2 / (n - 1) * kronecker(diag(q) - q %o% q, diag(p) - p %o% p)
    difference <- difference + contrast %*% as.vector(x - n * p %o% q)
    covariance <- covariance + contrast %*% v %*% t(contrast)
  }
  # The degrees of freedom are the rank of the covariance matrix: a row or column without
  # anybody adds none
  if (length(covariance) == 1 && covariance == 0) return(c(NA, NA, NA))
  keep <- which(diag(covariance) > 0)
  if (!length(keep)) return(c(NA, NA, NA))
  se <- sqrt(diag(covariance)[keep])
  z <- difference[keep] / se
  corr <- covariance[keep, keep, drop=FALSE] / outer(se, se)
  parts <- qr(corr, tol=1e-12)
  keep <- parts$pivot[seq_len(parts$rank)]
  if (!length(keep)) return(c(NA, NA, NA))
  x2 <- sum(z[keep] * solve(corr[keep, keep, drop=FALSE], z[keep]))
  c(x2, length(keep), pchisq(x2, length(keep), lower.tail = FALSE))
}
each_row <- diag(nrow(counts))
each_column <- diag(ncol(counts))
tests <- rbind(
  # the scores of the rows and of the columns are correlated
  "Ordinal association" = cmh("ordinal"),
  # the mean score of the columns differs between the rows
  "Nominal rows vs. ordinal columns" = cmh("means"),
  # any association
  "Nominal association" = cmh("nominal"))
six <- function(x) ifelse(is.na(x), "*", formatC(x, digits = 6, format = "f", drop0trailing = TRUE))
pv <- function(p) {
  if (is.na(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
cat("Generalised Cochran-Mantel-Haenszel tests\n")
cat(rows_title, "scores:", paste(row_scores, collapse = ", "), "\n")
cat(columns_title, "scores:", paste(column_scores, collapse = ", "), "\n")
for (name in rownames(tests))
  cat(name, ": ", six(tests[name, 1]), " DF = ", six(tests[name, 2]), " ", pv(tests[name, 3]), "\n", sep = "")
cat("Sample size =", sum(counts), "\n")
