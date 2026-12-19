# Base-R data-file exchange for the grid. No packages or user profiles required.
#
# Tables cross to and from the application as an exchange folder with one file per column:
# text as percent-escaped lines (%25, %0A, %0D), flags as raw bytes and numbers as
# little-endian doubles, all read and written in bulk, so a table of Excel's full height
# costs no per-cell work here.
args <- commandArgs(trailingOnly=TRUE)
fail <- function(message) stop(message, call.=FALSE)
json_string <- function(x) {
  escape <- function(x) {
    codes <- utf8ToInt(enc2utf8(x))
    paste0('"', paste0(vapply(codes, function(n) {
      if (n == 34L) '\\"' else if (n == 92L) '\\\\' else if (n < 32L) sprintf('\\u%04x', n) else intToUtf8(n)
    }, character(1)), collapse=''), '"')
  }
  vapply(x, escape, character(1), USE.NAMES=FALSE)
}
json <- function(x) {
  if (is.null(x)) return('null')
  if (is.list(x)) {
    parts <- vapply(x, json, character(1))
    if (!is.null(names(x))) return(paste0('{', paste0(json_string(names(x)), ':', parts, collapse=','), '}'))
    return(paste0('[', paste0(parts, collapse=','), ']'))
  }
  if (length(x) != 1L) return(json(unname(as.list(x))))
  if (is.na(x)) return('null')
  if (is.character(x)) return(json_string(x))
  if (is.logical(x)) return(if (x) 'true' else 'false')
  format(x, scientific=FALSE, trim=TRUE, digits=17)
}
column_type <- function(x) {
  if (!is.null(dim(x))) return(NA_character_)   # a matrix column is not one variable
  if (is.factor(x)) 'factor' else if (inherits(x, 'Date')) 'Date' else if (inherits(x, 'POSIXct')) 'POSIXct'
  else if (is.object(x)) NA_character_ else if (is.integer(x)) 'integer' else if (is.double(x)) 'double'
  else if (is.logical(x)) 'logical' else if (is.character(x)) 'character' else NA_character_
}
escape_lines <- function(x) {
  x <- enc2utf8(as.character(x)); x[is.na(x)] <- ''
  gsub('\r', '%0D', gsub('\n', '%0A', gsub('%', '%25', x, fixed=TRUE), fixed=TRUE), fixed=TRUE)
}
# A value's leading byte-order mark travels as %EF%BB%BF, because readLines would drop it from the first line of a file.
unescape_lines <- function(x) gsub('%25', '%', gsub('%EF%BB%BF', '\ufeff', gsub('%0D', '\r', gsub('%0A', '\n', x, fixed=TRUE), fixed=TRUE), fixed=TRUE), fixed=TRUE)
write_lines <- function(x, path) { con <- file(path, 'wb'); on.exit(close(con)); writeLines(escape_lines(x), con, useBytes=TRUE) }
read_lines <- function(path, n=NA) {
  if (!file.exists(path)) { if (is.na(n)) return(character()) else fail(paste('Missing exchange file', basename(path))) }
  x <- readLines(path, encoding='UTF-8', warn=FALSE)
  if (!is.na(n) && length(x) != n) fail(sprintf('%s holds %d values where %d were expected.', basename(path), length(x), n))
  unescape_lines(x)
}
write_doubles <- function(x, path) { con <- file(path, 'wb'); on.exit(close(con)); writeBin(as.double(x), con, size=8, endian='little') }
read_doubles <- function(path, n) {
  con <- file(path, 'rb'); on.exit(close(con)); x <- readBin(con, 'double', n=n, size=8, endian='little')
  if (length(x) != n) fail(paste('Short exchange file', basename(path))); x
}
write_bytes <- function(x, path) { con <- file(path, 'wb'); on.exit(close(con)); writeBin(as.raw(as.integer(x)), con) }
# Flags: 0 a value, 1 missing, 2 a member of a factor's NA level (R prints it as <NA> too, but it is a level, not missing).
read_flags <- function(path, n) {
  if (!file.exists(path)) return(integer(n))
  con <- file(path, 'rb'); on.exit(close(con)); x <- readBin(con, 'raw', n=n)
  if (length(x) != n) fail(paste('Short exchange file', basename(path))); as.integer(x)
}
read_bytes <- function(path, n) read_flags(path, n) == 1L
read_files <- function(path, folder) {
  if (tolower(tools::file_ext(path)) == 'rds') {
    objects <- list(readRDS(path)); names(objects) <- tools::file_path_sans_ext(basename(path))
  } else {
    env <- new.env(parent=emptyenv()); object_names <- load(path, envir=env)
    objects <- mget(object_names, envir=env, inherits=FALSE)
  }
  tables <- list(); skipped <- character(); t <- 0L
  for (object_name in names(objects)) {
    x <- objects[[object_name]]
    object_type <- if (is.matrix(x)) 'matrix' else 'data.frame'
    # Anything outside the exchange schema must stay in the original workspace.
    extra <- if (is.matrix(x)) {
      length(setdiff(names(attributes(x)), c('dim', 'dimnames'))) > 0L ||
        !is.null(names(dimnames(x))) || is.null(colnames(x))
    } else if (is.data.frame(x)) {
      !identical(class(x), 'data.frame') ||
        length(setdiff(names(attributes(x)), c('names', 'class', 'row.names'))) > 0L
    } else FALSE
    if (is.matrix(x) && (is.numeric(x) || is.character(x) || is.logical(x))) x <- as.data.frame(x, stringsAsFactors=FALSE, optional=TRUE)
    if (!is.data.frame(x)) { skipped <- c(skipped, paste0(object_name, ' (not a data frame or matrix)')); next }
    types <- vapply(x, column_type, character(1))
    if (anyNA(types) || ncol(x) == 0L) { skipped <- c(skipped, paste0(object_name, ' (unsupported or empty columns)')); next }
    extra_column <- function(column) {
      allowed <- if (is.factor(column)) c('levels', 'class') else if (inherits(column, 'Date')) 'class' else if (inherits(column, 'POSIXct')) c('class','tzone') else character()
      length(setdiff(names(attributes(column)), allowed)) > 0L ||
        (is.factor(column) && !identical(class(column), if (is.ordered(column)) c('ordered','factor') else 'factor')) ||
        (inherits(column, 'Date') && !identical(class(column), 'Date')) ||
        (inherits(column, 'POSIXct') && (!identical(class(column), c('POSIXct','POSIXt')) || length(attr(column,'tzone')) != 1L))
    }
    if (extra || any(vapply(x, extra_column, logical(1))))
      skipped <- c(skipped, paste0(object_name, ' (attributes outside the worksheet format)'))
    n <- nrow(x)
    if (n+1L > 1048576L || ncol(x) > 16384L) fail(paste('Table exceeds Excel dimensions:', object_name))
    columns <- vector('list', ncol(x))
    for (c in seq_along(x)) {
      column <- x[[c]]; type <- types[c]
      tz <- attr(column, 'tzone'); if (is.null(tz) || !length(tz)) tz <- ''
      lev <- levels(column)   # naLevel: the place of R's NA level among the levels, 0 for none
      columns[[c]] <- list(name=names(x)[c], type=type, levels=unname(as.list(lev[!is.na(lev)])), naLevel=match(NA_character_, lev, nomatch=0L), ordered=is.ordered(column), tzone=tz[1])
      nan <- if (is.double(column)) is.nan(column) else rep(FALSE, n)
      missing <- is.na(column) & !nan
      base <- file.path(folder, sprintf('col-%d-%d', t, c-1L))
      if (type %in% c('double', 'integer')) {
        v <- as.double(column); finite <- is.finite(v)
        kinds <- ifelse(missing, 0L, ifelse(finite, 1L, 2L))
        text <- ifelse(finite | missing, '', as.character(v))
        write_doubles(ifelse(finite, v, NaN), paste0(base, '.nums'))
      } else if (type == 'logical') {
        kinds <- ifelse(missing, 0L, 5L); text <- ifelse(missing, '', ifelse(column, 'TRUE', 'FALSE'))
      } else if (type == 'Date') {
        kinds <- ifelse(missing, 0L, 3L); text <- ifelse(missing, '', format(column, '%Y-%m-%d'))
        text[nan] <- 'NaN' # NaN is a value, distinct from NA; .raw uses NaN for "no override".
        num <- as.numeric(column); back <- suppressWarnings(as.numeric(as.Date(text, format='%Y-%m-%d')))
        raw <- ifelse(!missing & (!is.finite(num) | is.na(back) | back != num), num, NaN)
        if (any(!is.nan(raw))) write_doubles(raw, paste0(base, '.raw'))
      } else if (type == 'POSIXct') {
        kinds <- ifelse(missing, 0L, 3L); text <- ifelse(missing, '', format(column, '%Y-%m-%dT%H:%M:%OS6Z', tz='UTC'))
        text[nan] <- 'NaN'
        num <- as.numeric(column); back <- suppressWarnings(as.numeric(as.POSIXct(sub('Z$', '', text), format='%Y-%m-%dT%H:%M:%OS', tz='UTC')))
        raw <- ifelse(!missing & (!is.finite(num) | is.na(back) | back != num), num, NaN)
        if (any(!is.nan(raw))) write_doubles(raw, paste0(base, '.raw'))
      } else {
        # A member of a factor's NA level has no text either, so it shows as an empty cell; its kind (6) and flag (2) keep it
        # apart from a missing value, so that an unedited table is saved with the same codes.
        text <- as.character(column); in_na <- !missing & is.na(text); missing <- missing | in_na
        kinds <- ifelse(in_na, 6L, ifelse(missing, 0L, 2L)); text[missing] <- ''
        write_bytes(ifelse(in_na, 2L, as.integer(missing)), paste0(base, '.missing'))
      }
      write_bytes(kinds, paste0(base, '.kinds'))
      write_lines(text, paste0(base, '.txt'))
    }
    automatic <- .row_names_info(x) < 0L
    if (!automatic) write_lines(row.names(x), file.path(folder, sprintf('rows-%d.txt', t)))
    tables[[length(tables)+1L]] <- list(name=object_name, object=object_name, shape=object_type, rows=n, columns=columns, rowNames=!automatic,
      rowNamesType=if (is.integer(attr(x, 'row.names'))) 'integer' else 'character')
    t <- t + 1L
  }
  if (!length(tables)) fail(paste('No supported tables found.', paste(skipped, collapse='; ')))
  writeLines(json(list(name=basename(path), warnings=unname(as.list(skipped)), tables=tables)), file.path(folder, 'manifest.json'), useBytes=TRUE)
}
read_manifest <- function(path) read.csv(path, header=TRUE, colClasses='character', na.strings=NULL, check.names=FALSE, stringsAsFactors=FALSE, fileEncoding='UTF-8', blank.lines.skip=FALSE)
write_files <- function(folder, destination, format) {
  manifest <- read_manifest(file.path(folder, 'manifest.csv'))
  objects <- list()
  for (table in unique(manifest$table)) {
    meta <- manifest[manifest$table == table,,drop=FALSE]; columns <- list()
    n <- as.integer(meta$rows[1])
    column_names <- read_lines(file.path(folder, paste0('names-', table, '.txt')), nrow(meta))
    for (i in seq_len(nrow(meta))) {
      m <- meta[i,,drop=FALSE]; m$name <- column_names[i]; base <- file.path(folder, paste0('col-', table, '-', m$column))
      text <- read_lines(paste0(base, '.txt'), n); missing <- read_bytes(paste0(base, '.missing'), n); type <- m$type
      invalid <- function(bad) { if (any(bad & !missing)) fail(paste0('Invalid ',type,' value in ', m$object, ' / ', m$name, ', row ', which(bad & !missing)[1], '.')) }
      if (type %in% c('double','integer')) {
        value <- read_doubles(paste0(base, '.nums'), n); need <- is.na(value)
        parsed <- suppressWarnings(as.numeric(text[need]))
        bad <- rep(FALSE, n); bad[need] <- is.na(parsed) & !(text[need] %in% c('NaN','NA','')); invalid(bad)
        value[need] <- parsed
        if (type == 'integer') { invalid(!is.na(value) & (!is.finite(value) | value != trunc(value) | value > .Machine$integer.max | value < -.Machine$integer.max)); value <- as.integer(value) }
      } else if (type == 'logical') {
        invalid(!(toupper(text) %in% c('TRUE','FALSE','T','F','1','0','')))
        value <- toupper(text) %in% c('TRUE','T','1'); missing <- missing | text == ''
      } else if (type == 'factor') {
        # The recorded levels keep their order, with R's NA level, if there was one, back in its place (naLevel: its place, 0 for
        # none, 'true' from earlier versions for last); labels typed since come after them. The codes are set directly, so a
        # missing value stays missing and a member of the NA level stays a member.
        lev <- read_lines(file.path(folder, paste0('levels-', table, '-', m$column, '.txt')))
        in_na <- read_flags(paste0(base, '.missing'), n) == 2L
        na_at <- if (identical(m$naLevel, 'true')) length(lev) + 1L else suppressWarnings(as.integer(m$naLevel))
        if (is.na(na_at)) na_at <- 0L
        if (na_at < 0L || na_at > length(lev) + 1L || (na_at == 0L && any(in_na))) fail(paste0('The NA level of ', m$object, ' / ', m$name, ' cannot be kept.'))
        present <- !missing & !in_na
        full <- unique(c(lev, text[present])); codes <- match(text, full); codes[!present] <- NA_integer_
        if (na_at > 0L) {
          later <- !is.na(codes) & codes >= na_at; codes[later] <- codes[later] + 1L
          full <- append(full, NA_character_, after=na_at - 1L); codes[in_na] <- na_at
        }
        value <- structure(codes, levels=full, class=if (m$ordered == 'true') c('ordered','factor') else 'factor')
      } else if (type %in% c('Date','POSIXct')) {
        missing <- missing | text == ''; rawText <- read_lines(paste0(base, '.raw'), n)
        nonfinite <- !nzchar(rawText) & text %in% c('Inf', '-Inf', 'NaN'); rawText[nonfinite] <- text[nonfinite]
        has_raw <- nzchar(rawText)
        raw <- suppressWarnings(as.numeric(rawText))
        if (type == 'Date') {
          value <- as.Date(rep(NA_real_,length(text)), origin='1970-01-01')
          value[has_raw] <- as.Date(raw[has_raw],origin='1970-01-01')
          idx <- !has_raw & !missing; invalid(!has_raw & !grepl('^[0-9]{4}-[0-9]{2}-[0-9]{2}$',text))
          value[idx] <- suppressWarnings(as.Date(text[idx],format='%Y-%m-%d'))
        } else {
          value <- as.POSIXct(rep(NA_real_,length(text)),origin='1970-01-01',tz='UTC')
          value[has_raw] <- as.POSIXct(raw[has_raw],origin='1970-01-01',tz='UTC')
          idx <- !has_raw & !missing
          normalized <- sub('Z$','',sub(' ','T',text))
          invalid(!has_raw & !grepl('^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\\.[0-9]+)?$',normalized))
          value[idx] <- suppressWarnings(as.POSIXct(normalized[idx],format='%Y-%m-%dT%H:%M:%OS',tz='UTC'))
          attr(value,'tzone') <- m$tzone
        }
        invalid(is.na(value) & !(has_raw & rawText == 'NaN'))
      } else value <- text
      if (!is.factor(value)) value[missing] <- NA   # a factor's codes are set: NA assigned to one with an NA level would join it
      columns[[i]] <- value
    }
    names(columns) <- column_names
    # Row names as the original stored them: none (automatic), integer, or character.
    row_names <- read_lines(file.path(folder, paste0('rows-', table, '.txt')))
    if (length(row_names) != n || anyDuplicated(row_names) || anyNA(row_names)) row_names <- .set_row_names(n)
    else if (identical(meta$rowNamesType[1], 'integer') && !anyNA(suppressWarnings(as.integer(row_names)))) row_names <- as.integer(row_names)
    value <- structure(columns, class='data.frame', row.names=row_names)
    if (meta$shape[1] == 'matrix') value <- as.matrix(value)
    objects[[meta$object[1]]] <- value
  }
  if (format == 'rds') {
    if (length(objects) != 1L) fail('An RDS file contains one table. Save the current worksheet or choose RData for all worksheets.')
    saveRDS(objects[[1]],destination,version=3)
  } else {
    env <- list2env(objects,parent=emptyenv()); save(list=names(objects),file=destination,envir=env,version=3)
  }
}
tryCatch({
  if (args[1] == 'read') read_files(args[2],args[3])
  else if (args[1] == 'write') write_files(args[2],args[3],args[4])
  else fail('Unknown R data-file action.')
}, error=function(e) { cat(conditionMessage(e),'\n',file=stderr()); quit(status=1L) })
