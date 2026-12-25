# StatsDirect recipe: generalised Cochran-Mantel-Haenszel tests of an r by c table in strata.
# The data and settings above come from the run.
# settings: row_scores = values1, column_scores = values2

# Generalised Cochran-Mantel-Haenszel tests (Landis, Heyman and Koch 1978). In each stratum
# the counts have, with the totals of their rows and columns given and no association,
# known expectations and covariances. The differences between the counts and what is
# expected are added over the strata, and so are the covariances
row_scores <- if (is.null(row_scores)) seq_len(nrow(counts)) else unlist(row_scores)
column_scores <- if (is.null(column_scores)) seq_len(ncol(counts)) else unlist(column_scores)
cmh <- function(contrast) {
  difference <- 0
  covariance <- 0
  for (k in seq_len(dim(counts)[3])) {
    x <- counts[, , k]
    n <- sum(x)
    if (n < 2) next                       # a stratum of one person, or of none, adds nothing
    p <- rowSums(x) / n
    q <- colSums(x) / n
    v <- n^2 / (n - 1) * kronecker(diag(q) - q %o% q, diag(p) - p %o% p)
    difference <- difference + contrast %*% as.vector(x - n * p %o% q)
    covariance <- covariance + contrast %*% v %*% t(contrast)
  }
  # The degrees of freedom are the rank of the covariance matrix: a row or column without
  # anybody adds none
  parts <- qr(covariance, tol = 1e-9)
  keep <- parts$pivot[seq_len(parts$rank)]
  if (length(keep) == 0) return(c(NA, NA, NA))
  x2 <- sum(difference[keep] * solve(covariance[keep, keep], difference[keep]))
  c(x2, length(keep), pchisq(x2, length(keep), lower.tail = FALSE))
}
each_row <- diag(nrow(counts))
each_column <- diag(ncol(counts))
tests <- rbind(
  # the scores of the rows and of the columns are correlated
  "Ordinal association" = cmh(t(column_scores) %x% t(row_scores)),
  # the mean score of the columns differs between the rows
  "Nominal rows vs. ordinal columns" = cmh(t(column_scores) %x% each_row),
  # any association
  "Nominal association" = cmh(each_column %x% each_row))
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
