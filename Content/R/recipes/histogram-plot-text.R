# From the help's R code (graphics/histogram_text.htm); the data and settings above come from the run.
# data: series... = data
# settings: chart = chartSettings
# hand-edited: every selected column is drawn, in the bins of the run

# Histogram (text-based): for the StatsDirect help example (Aziz et al. 1996, the sperm
# deformity index of 116 men whose partners did not conceive) StatsDirect chose nine bins of
# width 10 with "neat" mid-points 110 to 190, so the bin edges are 105, 115, ..., 195
histograms <- sd_chart_get("histograms", list())
for (i in seq_along(series)) {
  x <- series[[i]][!is.na(series[[i]])]
  name <- names(series)[i]
  edges <- if (length(histograms) >= i) sort(suppressWarnings(as.numeric(unlist(histograms[[i]]$edges)))) else numeric(0)
  # A report from before the bins were recorded: R's own choice of neat bins
  if (length(edges) < 2 || diff(range(edges)) == 0) edges <- if (min(x) == max(x)) min(x) + c(-1, 1) else pretty(x, nclass.Sturges(x))
  mids <- (head(edges, -1) + tail(edges, -1)) / 2

  # A value equal to a bin's upper limit is counted in that bin, and one outside the bins in the
  # nearest; the tolerance is for limits that carry a rounding error
  tolerance <- max(diff(range(edges)) * 1e-9, max(abs(edges)) * 1e-15)
  inner <- edges[-c(1, length(edges))] + tolerance
  counts <- tabulate(findInterval(x, inner, left.open = TRUE) + 1, nbins = length(mids))
  cat("n =", length(x), "  range", min(x), "to", max(x), "\n")
  print(data.frame(mid_point = mids, count = counts))

  # The text histogram as StatsDirect prints it: the highest bin first, its count at
  # the left, then the mid-point and a bar of "=" signs. The bars are on the scale of
  # the count ruler drawn beneath them, which ends at a neat value above the largest
  # count (for some data StatsDirect's neat value differs from pretty()'s), and the
  # full width of 60 characters stands for that value
  ruler <- pretty(c(0, max(counts)))
  bar <- strrep("=", round(counts / max(ruler) * 60))
  # a bin with a count too small for one sign is marked with a colon
  bar[counts > 0 & bar == ""] <- ":"
  labels <- formatC(mids, digits = 12, format = "g", width = 1)
  cat("Distribution of", name, "\n")
  cat("Counts     Mid-points\n")
  for (j in rev(seq_along(mids)))
    cat(formatC(counts[j], width = -6), "|", formatC(labels[j], width = max(4, nchar(labels))), bar[j], "\n")
  cat("Count ruler:", ruler, "\n")
  cat("Mid-points for", name, "\n")

  # The same bins drawn as an ordinary histogram, labelled at the bin mid-points
  plot(structure(list(breaks = edges, counts = counts, density = counts / sum(counts) / diff(edges), mids = mids,
                      xname = name, equidist = TRUE), class = "histogram"),
       main = paste("Distribution of", name), ylab = "Counts", xlab = paste("Mid-points for", name), xaxt = "n")
  axis(1, at = mids)
}
