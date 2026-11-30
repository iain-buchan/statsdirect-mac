# Prepare explicit dependencies in a user-approved AI suggestion immediately before R evaluates them.
# Analyse the parsed expression, so comments, strings and quoted or unevaluated code cannot install anything.
local({
  name_of <- function(value) {
    if (is.name(value)) return(as.character(value))
    if (is.character(value) && length(value) == 1L && !is.na(value)) return(value)
    ""
  }

  base_binding <- function(name, envir) {
    while (!identical(envir, baseenv()) && !identical(envir, emptyenv())) {
      if (exists(name, envir, inherits = FALSE)) return(FALSE)
      envir <- parent.env(envir)
    }
    identical(envir, baseenv())
  }

  namespace_package <- function(expr, envir) {
    if (!is.call(expr) || length(expr) != 3L || !identical(expr[[1L]], quote(`::`)) ||
        !base_binding("::", envir) || !nzchar(name_of(expr[[3L]]))) return("")
    name_of(expr[[2L]])
  }

  guarded_install <- function(expr, envir) {
    # Recognise only a negated namespace check followed by a single install
    # of that very package from CRAN. All other conditionals run untouched.
    if (length(expr) != 3L) return("")
    condition <- expr[[2L]]
    if (!is.call(condition) || length(condition) != 2L || !identical(condition[[1L]], quote(`!`)) ||
        !base_binding("!", envir)) return("")
    probe <- condition[[2L]]
    if (!is.call(probe)) return("")
    head <- probe[[1L]]
    base_probe <- identical(head, quote(requireNamespace)) && base_binding("requireNamespace", envir)
    if (!(base_probe || (identical(namespace_package(head, envir), "base") &&
                        identical(name_of(head[[3L]]), "requireNamespace")))) return("")
    check <- tryCatch(match.call(base::requireNamespace, probe, expand.dots = FALSE), error = function(e) NULL)
    if (is.null(check) || !is.character(check[["package"]]) || !is.null(check[["..."]])) return("")
    if ("quietly" %in% names(check) && !isTRUE(check[["quietly"]]) && !identical(check[["quietly"]], FALSE)) return("")
    package <- name_of(check[["package"]])
    if (!nzchar(package)) return("")

    action <- expr[[3L]]
    if (!is.call(action)) return("")
    if (identical(action[[1L]], quote(`{`))) {
      if (length(action) != 2L || !base_binding("{", envir)) return("")
      action <- action[[2L]]
      if (!is.call(action)) return("")
    }
    head <- action[[1L]]
    if (!identical(namespace_package(head, envir), "utils") ||
        !identical(name_of(head[[3L]]), "install.packages")) return("")
    args <- tryCatch(match.call(utils::install.packages, action, expand.dots = FALSE), error = function(e) NULL)
    if (is.null(args) || !all(names(as.list(args)[-1L]) %in% c("pkgs", "repos")) ||
        !identical(args[["pkgs"]], package) ||
        !(is.character(args[["repos"]]) && length(args[["repos"]]) == 1L &&
          args[["repos"]] %in% c("https://cran.r-project.org", "https://cloud.r-project.org"))) return("")
    package
  }

  referenced_package <- function(expr, envir, depth = 0L) {
    if (!is.call(expr) || depth >= 20L) return("")
    head <- expr[[1L]]
    package <- namespace_package(if (is.call(head)) head else expr, envir)
    if (nzchar(package) && (package != "base" || !is.call(head))) return(package)

    func <- if (identical(package, "base") && is.call(head)) name_of(head[[3L]]) else {
      name <- name_of(head)
      if (!nzchar(name) || !base_binding(name, envir)) return("")
      name
    }
    if (func == "if" && depth == 0L) return(guarded_install(expr, envir))
    if (func %in% c("library", "require")) {
      call <- tryCatch(match.call(get(func, baseenv()), expr), error = function(e) NULL)
      if (is.null(call) || !is.null(call[["lib.loc"]])) return("")
      character_only <- call[["character.only"]]
      if (!(is.null(character_only) || identical(character_only, FALSE) ||
            (identical(character_only, TRUE) && is.character(call[["package"]])))) return("")
      return(name_of(call[["package"]]))
    }
    # These base forms evaluate their right-hand side or their expr promise.
    # Do not descend into other arguments, branches or function bodies.
    if (func %in% c("<-", "=", "<<-") && length(expr) == 3L)
      return(referenced_package(expr[[3L]], envir, depth + 1L))
    if (func == "(" && length(expr) == 2L)
      return(referenced_package(expr[[2L]], envir, depth + 1L))
    if (func %in% c("suppressMessages", "suppressPackageStartupMessages", "invisible", "print") &&
        length(expr) == 2L &&
        (is.null(names(expr)) || isTRUE(names(expr)[[2L]] %in% c("", "expr", "x"))))
      return(referenced_package(expr[[2L]], envir, depth + 1L))
    ""
  }

  function(expression, envir = .GlobalEnv,
           install = utils::install.packages, available = utils::available.packages) {
    package <- referenced_package(substitute(expression), envir)
    if (!grepl("^[A-Za-z]([A-Za-z0-9.]*[A-Za-z0-9])?$", package) ||
        isNamespaceLoaded(package) || length(find.package(package, quiet = TRUE))) return(invisible())
    fail <- function(detail) {
      stop("Could not install the R package ", sQuote(package), ": ", detail, call. = FALSE)
    }
    paths <- strsplit(Sys.getenv("R_LIBS_USER"), .Platform$path.sep, fixed = TRUE)[[1L]]
    if (!length(paths) || !nzchar(paths[[1L]]))
      fail("R has no personal package library. Set R_LIBS_USER and run again.")
    personal <- path.expand(paths[[1L]])
    if (!dir.exists(personal)) dir.create(personal, mode = "0700", recursive = TRUE, showWarnings = FALSE)
    if (!dir.exists(personal) || file.access(personal, 2L) != 0L)
      fail("R's personal package library is not writable.")
    .libPaths(c(.libPaths(), personal))
    # The personal library may have been created by another R since this session started.
    if (length(find.package(package, lib.loc = personal, quiet = TRUE))) return(invisible())
    mirror <- "https://cran.r-project.org"
    message("Checking CRAN for the R package ", package, "…")
    previous <- options(timeout = 60, install.packages.check.source = "no")
    on.exit(options(previous), add = TRUE)
    with_failure <- function(call) tryCatch(call, error = function(e) fail(conditionMessage(e)))
    type <- .Platform$pkgType
    binaries <- NULL
    if (startsWith(type, "mac.binary")) {
      binaries <- with_failure(available(contriburl = utils::contrib.url(mirror, type), method = "libcurl"))
    }
    if (!is.null(binaries) && package %in% rownames(binaries)) {
      message("Installing ", package, " from CRAN (binary)…")
      with_failure(install(package, lib = personal, repos = mirror, available = binaries,
                           dependencies = NA, type = type, method = "libcurl", lock = TRUE))
    } else {
      message("Installing ", package, " from CRAN (source). R may need build tools.")
      with_failure(install(package, lib = personal, repos = mirror, dependencies = NA,
                           type = "source", method = "libcurl"))
    }
    if (!length(find.package(package, lib.loc = personal, quiet = TRUE)))
      fail("installation did not complete. Check R’s messages above for the cause, then run again.")
    invisible()
  }
})
