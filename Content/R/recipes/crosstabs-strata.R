# StatsDirect recipe: Crosstabs of two classifiers in the strata of a third.
# The data and settings above come from the run.
# data: rows = c1, columns = c2, strata = c3
# settings: confidence = cco, study_type = study_type, symmetrical = symmetrical

# The categories of a classifier in the report's order: numbers by size, then text
categories <- function(v) {
  v <- sort(unique(as.character(v[!is.na(v)])), method = "radix")
  number <- suppressWarnings(as.numeric(v))
  v[order(is.na(number), number, method = "radix")]
}
row_categories <- categories(rows)
column_categories <- categories(columns)
# An asymmetrical table can have empty rows or columns added, so that both have all of the categories
if (isTRUE(unlist(symmetrical)))
  row_categories <- column_categories <- categories(c(row_categories, column_categories))

# A table for each stratum. A person with a blank in any of the classifiers is left out
counts <- table(factor(rows, row_categories), factor(columns, column_categories),
                factor(strata, categories(strata)), dnn = c(rows_title, columns_title, strata_title))
print(counts)

# Two by two tables are pooled as studies are in a meta-analysis. The second category of the
# rows is the exposed group, the first is the group that it is compared with, and the
# second category of the columns is the outcome
if (all(dim(counts)[1:2] == 2)) {
  exposed_total <- colSums(counts[2, , ])
  exposed_cases <- counts[2, 2, ]
  control_total <- colSums(counts[1, , ])
  control_cases <- counts[1, 2, ]
  strata <- study <- substr(dimnames(counts)[[3]], 1, 50)
  # The analysis of odds ratios names the groups as its example in the Help does. For
  # Crosstabs it always gives the pooled exact figures
  smokers <- exposed_total
  smokers_cancer <- exposed_cases
  nonsmokers <- control_total
  nonsmokers_cancer <- control_cases
  pooled_exact <- TRUE
}
