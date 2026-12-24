# StatsDirect recipe: Crosstabs of two classifiers with the chi-square and exact tests, as the help shows them in R.
# From the help's R code (basic_descriptive_statistics/crosstabs.htm); the data and settings above come from the run.
# data: rows = c1, columns... = c2
# settings: confidence = cco, exact = doExact, proceed = proceed, symmetrical = symmetrical, scores = scores

# Crosstabs: a table of the first classifier (rows) by each of the others (columns), with
# the contingency table analysis of each
six <- function(x) {
  ifelse(is.finite(x), formatC(x, digits = 6, format = "f", drop0trailing = TRUE), "*")
}
pv <- function(p) {
  if (!is.finite(p)) "P = *" else if (p < 0.0001) "P < 0.0001" else
    paste("P =", formatC(p, digits = 4, format = "f", drop0trailing = TRUE))
}
# The report makes the exact test only if it was asked for, and for whole counts of no more
# than 100,000 in all. A large table can need more memory than there is; the hybrid
# approximation is then tried
if (!exists("exact", inherits = FALSE) || is.null(exact)) exact <- TRUE
exact_test <- function(x) {
  if (!exact || min(dim(x)) < 2 || any(x != floor(x)) || sum(x) > 1e5) return("not calculated")
  for (hybrid in c(FALSE, TRUE)) {
    p <- tryCatch(fisher.test(x, workspace = 2.5e7, hybrid = hybrid)$p.value, error = function(e) NA)
    if (!is.na(p)) return(paste0(pv(p), if (hybrid) " (hybrid approximation)"))
  }
  "not possible, use Monte Carlo"
}
percent <- function(x) {
  x[!is.finite(x)] <- NA                    # a row or column without anybody
  print(round(100 * x, 2), na.print = "*")
}
# The categories of a classifier in the report's order: numbers by size, then text
categories <- function(v) {
  v <- sort(unique(as.character(v[!is.na(v)])), method = "radix")
  number <- suppressWarnings(as.numeric(v))
  v[order(is.na(number), number, method = "radix")]
}

analyse <- function(counts, row_score, column_score) {
  print(counts)
  percent(prop.table(counts, 1))            # % of row
  percent(prop.table(counts, 2))            # % of col
  # A row or column without anybody is left out of the tests; the others keep their scores
  two_by_two <- all(dim(counts) == 2)
  n <- sum(counts)
  used_rows <- rowSums(counts) > 0
  used_columns <- colSums(counts) > 0
  row_score <- row_score[used_rows]
  column_score <- column_score[used_columns]
  o <- unclass(counts)[used_rows, used_columns, drop = FALSE]
  rows <- rowSums(o)
  cols <- colSums(o)
  expected <- outer(rows, cols) / n

  # Nominal independence: Pearson's chi-square without Yates' correction, as
  # chisq.test(counts, correct = FALSE) gives it, the likelihood ratio G-square, and the
  # Fisher-Freeman-Halton exact test, which fisher.test gives for a table larger than 2 by 2
  df <- (nrow(o) - 1) * (ncol(o) - 1)
  x2 <- sum((o - expected)^2 / expected)
  cat("Chi-square =", six(x2), " DF =", df, " ", pv(pchisq(x2, df, lower.tail = FALSE)), "\n")
  g2 <- 2 * sum(o * log(o / expected), na.rm = TRUE)   # 0 log 0 counts as 0
  cat("G-square =", six(g2), " DF =", df, " ", pv(pchisq(g2, df, lower.tail = FALSE)), "\n")
  cat("Fisher-Freeman-Halton exact", exact_test(o), "\n")
  cat("Expected counts below 5:", sum(expected < 5), "of", length(o), "\n")

  # ANOVA: a chi-square comparing the mean row score between the columns, (n - 1) times the
  # between-column sum of squares over the total sum of squares, with the number of columns
  # less 1 as its degrees of freedom
  row_centred <- row_score - sum(rows * row_score) / n
  column_centred <- column_score - sum(cols * column_score) / n
  row_ss <- sum(rows * row_centred^2)
  chi_eq <- (n - 1) * sum(colSums(o * row_centred)^2 / cols) / row_ss
  cat("Chi-square for equality of mean column scores =", six(chi_eq), " DF =", ncol(o) - 1, " ",
      pv(pchisq(chi_eq, ncol(o) - 1, lower.tail = FALSE)), "\n")

  # Linear trend: the correlation between the row and column scores, and Mantel-Haenszel's
  # chi-square (n - 1) r^2 with one degree of freedom
  r <- sum(o * outer(row_centred, column_centred)) / sqrt(row_ss * sum(cols * column_centred^2))
  m2 <- (n - 1) * r^2
  cat("Sample correlation (r) =", six(r), "\n")
  cat("Chi-square for linear trend (M2) =", six(m2), " DF = 1 ",
      pv(pchisq(m2, 1, lower.tail = FALSE)), "\n")

  # Nominal association: phi, Pearson's contingency coefficient and Cramer's V, which has a
  # sign for a 2 by 2 table
  cat("Phi =", six(sqrt(x2 / n)), "\n")
  cat("Pearson's contingency =", six(sqrt(x2 / (x2 + n))), "\n")
  v <- if (!two_by_two) sqrt(x2 / (n * (min(dim(o)) - 1))) else
    if (df == 1) (o[1, 1] * o[2, 2] - o[1, 2] * o[2, 1]) / sqrt(prod(rows, cols)) else NA
  cat("Cramer's V =", six(v), if (two_by_two) "(signed)", "\n")

  # Ordinal association: Goodman and Kruskal's gamma and Kendall's tau-b from the concordant
  # and discordant pairs, each with two standard errors (Agresti 2002, Brown and Benedetti
  # 1977): one for a test that the measure is 0, one under independence
  R <- nrow(o)
  C <- ncol(o)
  conc <- disc <- o * 0
  for (i in 1:R) for (j in 1:C) {
    conc[i, j] <- sum(o[(1:R) > i, (1:C) > j]) + sum(o[(1:R) < i, (1:C) < j])
    disc[i, j] <- sum(o[(1:R) > i, (1:C) < j]) + sum(o[(1:R) < i, (1:C) > j])
  }
  cc <- sum(o * conc)                       # concordant pairs, counted twice
  dc <- sum(o * disc)                       # discordant pairs, counted twice
  gamma <- (cc - dc) / (cc + dc)
  se_gamma <- 4 / (cc + dc)^2 * sqrt(sum(o * (dc * conc - cc * disc)^2))
  v_ind <- max(0, sum(o * (conc - disc)^2) - (cc - dc)^2 / n)
  se_gamma_ind <- 2 / (cc + dc) * sqrt(v_ind)
  dr <- n^2 - sum(rows^2)
  dcl <- n^2 - sum(cols^2)
  taub <- (cc - dc) / sqrt(dr * dcl)
  vij <- outer(rows, cols, function(a, b) a * dcl + b * dr)
  vt <- max(0, sum(o * (2 * sqrt(dr * dcl) * (conc - disc) + taub * vij)^2) -
        n^3 * taub^2 * (dr + dcl)^2)
  se_taub <- sqrt(vt) / (dr * dcl)
  se_taub_ind <- 2 * sqrt(v_ind / (dr * dcl))
  z <- qnorm((1 + confidence) / 2)
  show <- function(label, est, se) {
    tested <- isTRUE(se > 0)                # without a standard error there is no test
    margin <- if (tested) z * se else NA
    cat(label, " SE =", six(se), " ", pv(if (tested) 2 * pnorm(-abs(est / se)) else NA),
        paste0(" ", 100 * confidence, "% CI ="), six(est - margin), "to", six(est + margin), "\n")
  }
  cat("Goodman-Kruskal gamma =", six(gamma), "\n")
  show("Approximate test of gamma = 0:", gamma, se_gamma)
  show("Approximate test of independence:", gamma, se_gamma_ind)
  cat("Kendall tau-b =", six(taub), "\n")
  show("Approximate test of tau-b = 0:", taub, se_taub)
  show("Approximate test of independence:", taub, se_taub_ind)
}

for (i in seq_along(columns)) {
  if (length(columns) > 1) cat("\n", rows_title, " by ", names(columns)[i], "\n", sep = "")
  if (length(proceed) >= i && !proceed[[i]]) {
    cat("A large table, which the run left out\n")
    next
  }
  row_categories <- categories(rows)
  column_categories <- categories(columns[[i]])
  # An asymmetrical table can have empty rows or columns added, so that both have all of the categories
  if (length(symmetrical) >= i && symmetrical[[i]])
    row_categories <- column_categories <- categories(c(row_categories, column_categories))
  # A person with either one blank is left out of the table
  counts <- table(factor(rows, row_categories), factor(columns[[i]], column_categories),
                  dnn = c(rows_title, names(columns)[i]))
  if (sum(counts) == 0) next
  # Each row has a score and each column has one: 1, 2, 3 and so on unless others were given
  given <- if (length(scores) >= i) lapply(scores[[i]], unlist)
  analyse(counts,
          if (length(given$rows) == nrow(counts)) given$rows else seq_len(nrow(counts)),
          if (length(given$columns) == ncol(counts)) given$columns else seq_len(ncol(counts)))
}
