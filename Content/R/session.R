# Persistent local R session. Ordinary plots go to a multipage PDF per device;
# the pane displays every page after the completion marker. Report charts use
# their separate SVG path, and a script can still open an explicit graphics device.
options(warn = 1)
# The program keeps a library for the packages its R operations install (svglite for charts, mcr for method comparison
# regression) beside its runs; a script continued here finds them too. STATSDIRECT_R_FOLDER moves the folder, as for those runs.
local({
  folder <- Sys.getenv("STATSDIRECT_R_FOLDER")
  if (!nzchar(folder)) folder <- path.expand("~/Library/Application Support/StatsDirect Viewer")
  rlib <- file.path(folder, "R Library")
  dir.create(rlib, recursive = TRUE, showWarnings = FALSE)
  .libPaths(c(rlib, .libPaths()))
})
local({
  args <- commandArgs(trailingOnly = TRUE)
  marker <- args[1L]
  results_only <- "results-only" %in% args[-1L]
  prepare_packages <- "prepare-ai-packages" %in% args[-1L]
  run_script <- function(path) {
    if (!prepare_packages) return(source(path, local = .GlobalEnv, echo = !results_only, print.eval = TRUE))
    this_script <- sub("^--file=", "", grep("^--file=", commandArgs(), value = TRUE)[[1L]])
    helper <- file.path(dirname(this_script), "script-packages.R")
    setup <- source(helper, local = new.env(parent = baseenv()))$value
    expressions <- parse(file = path, keep.source = TRUE)
    for (i in seq_along(expressions)) {
      expr <- expressions[[i]]
      if (is.call(expr)) expressions[[i]] <- as.call(list(quote(`{`), as.call(list(setup, expr)), expr))
    }
    # Keep the source references so source() still echoes the original script.
    source(exprs = expressions, local = .GlobalEnv, echo = !results_only, print.eval = TRUE)
  }
  if (!results_only) {
    cat(R.version.string, "\n", sep = "")
    cat("Working directory: ", getwd(), "\n", sep = "")
  }
  # Charts drawn without a file name go in the window's own folder, which StatsDirect removes when the window closes;
  # R works in the user's home folder.
  plots_folder <- Sys.getenv("STATSDIRECT_R_PLOTS")
  session_directory <- if (nzchar(plots_folder)) plots_folder else getwd()
  input <- file("stdin", open = "r")
  run_number <- 0L
  repeat {
    path <- readLines(input, n = 1, warn = FALSE)
    if (!length(path)) break
    run_number <- run_number + 1L
    plot_number <- 0L
    automatic_device <- function(...) {
      # Forward only arguments supplied by the caller; pdf() applies its own
      # defaults, including pdf.options(), and accepts an explicit file=NULL.
      args <- mget(as.character(names(as.list(match.call())[-1L])), envir = environment(), inherits = FALSE)
      plot_number <<- plot_number + 1L
      # Each run/device owns its file, so later plots cannot replace earlier output.
      if (!"file" %in% names(args)) {
        name <- file.path(session_directory, sprintf("plots-%04d-%03d", run_number, plot_number))
        onefile <- if ("onefile" %in% names(args)) args$onefile else grDevices::pdf.options()$onefile
        args$file <- paste0(name, if (isTRUE(onefile)) ".pdf" else "-%03d.pdf")
      }
      do.call(grDevices::pdf, args)
    }
    # dev.new() discards arguments absent from the device's formal signature.
    formals(automatic_device) <- formals(grDevices::pdf)
    options(device = automatic_device)
    devices_before <- grDevices::dev.list()
    tryCatch(run_script(path),
      error = function(e) cat("Error: ", conditionMessage(e), "\n", sep = ""),
      interrupt = function(e) cat("Interrupted\n"))
    # Flush every device opened by this run, including explicitly named PDFs,
    # even after an R error. This leaves complete files for the output pane.
    for (device in setdiff(grDevices::dev.list(), devices_before)) {
      tryCatch(grDevices::dev.off(device), error = function(e) NULL)
    }
    unlink(path)
    cat("\n", marker, "\n", sep = "")
    flush.console()
  }
  close(input)
})
