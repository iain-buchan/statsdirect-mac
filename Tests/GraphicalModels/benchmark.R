# Standalone R oracle for the StatsDirect Mac graphical-model editor.
# Use only with a test library, never from the app. See benchmark.md.
suppressPackageStartupMessages(library(dagitty))
suppressPackageStartupMessages(library(jsonlite))

# These synthetic graphs are generated without importing any editor code or test data.
# Vector position i in validity corresponds to the ordinary little-endian subset mask i - 1,
# where the variables are measured non-endpoints in the supplied eligible order.
subsets <- function(labels) {
    lapply(0:(2^length(labels) - 1L), function(mask) {
        labels[as.logical(intToBits(mask)[seq_along(labels)])]
    })
}

# Independent shape check, also useful for allocating the extra latent-labelled fixtures.
acyclic <- function(nodes, from, to) {
    while (length(nodes)) {
        roots <- setdiff(nodes, to[from %in% nodes])
        if (!length(roots)) return(FALSE)
        nodes <- setdiff(nodes, roots)
    }
    TRUE
}

run <- function(file, limitsOnly) {
    out <- file(file, open = "wt", encoding = "UTF-8")
    on.exit(close(out))
    start <- proc.time()[["elapsed"]]
    counts <- c(graphs=0L, acyclic=0L, cyclic=0L, hidden=0L, choices=0L, valid=0L)
    cat(R.version.string, R.version$platform, "\n")
    for (package in c("dagitty","V8","jsonlite")) {
        cat(package, packageDescription(package)$Version, find.package(package), "\n")
    }
    fixture <- function(id, family, nodes, from, to, hidden = character()) {
        stopifnot(length(from) == length(to), !anyDuplicated(nodes), all(c("X","Y") %in% nodes),
                  all(c(from, to, hidden) %in% nodes), !any(hidden %in% c("X","Y")))
        roles <- ifelse(nodes == "X", " [exposure]", ifelse(nodes == "Y", " [outcome]",
                        ifelse(nodes %in% hidden, " [latent]", "")))
        arrows <- if (length(from)) paste(from, "->", to) else character()
        g <- dagitty(paste("dag {", paste(c(paste0(nodes,roles), arrows),collapse="; "), "}"))
        ok <- isAcyclic(g)
        loop <- as.character(findCycle(g))
        if (ok != acyclic(nodes, from, to) || ok != !length(loop))
            stop("Acyclicity checks disagree for ", id, " ", g)
        eligible <- setdiff(nodes, c("X","Y",hidden))
        minimal <- list()
        valid <- logical()
        if (ok) {
            minimal <- unname(lapply(adjustmentSets(g, exposure="X", outcome="Y",
                                                   type="minimal", effect="total"),
                                    function(a) as.list(as.character(a))))
            valid <- vapply(subsets(eligible), function(z) {
                isAdjustmentSet(g, Z=z, exposure="X", outcome="Y")
            }, logical(1))
        }
        record <- list(id=id, family=family, nodes=as.list(nodes),
                       edges=unname(Map(function(a,b) list(a,b), from, to)),
                       hidden=as.list(hidden), exposure="X", outcome="Y",
                       eligible=as.list(eligible), acyclic=ok, cycle=as.list(loop),
                       sets=minimal, valid=I(valid))
        writeLines(toJSON(record, auto_unbox=TRUE, digits=NA), out)
        counts <<- counts + c(1L, ok, !ok, length(hidden)>0, length(valid), sum(valid))
        if (!(counts[1L] %% 500L)) cat(id, paste(names(counts),counts,sep="="), "\n")
        invisible(ok)
    }
    specific <- function(id, arrows, latent=character(), extra=character()) {
        pairs <- strsplit(strsplit(arrows, " ", fixed=TRUE)[[1]], ">", fixed=TRUE)
        nodes <- unique(c("X", "Y", unlist(pairs), extra))
        fixture(id, "target", nodes, vapply(pairs, "[", "", 1L), vapply(pairs, "[", "", 2L), latent)
    }
    if (limitsOnly) {
        # Seven or eight independent paths X <- A_i -> B_i -> Y. Every minimal
        # adjustment chooses exactly one of A_i and B_i per path.
        for (k in 7:8) {
            a <- LETTERS[seq_len(k)]
            b <- LETTERS[k + seq_len(k)]
            fixture(paste0("limit-",k), "limit", c("X","Y",a,b),
                    c(a,a,b), c(rep("X",k),b,rep("Y",k)))
        }
    } else {
        # X = Coaching, Y = Exam score, P = Prior score, M = Practice, S = Survey reply.
        coaching <- "P>X P>Y X>M M>Y X>S Y>S"
        specific("coaching", coaching)
        specific("coaching-cycle", paste(coaching, "Y>X"))
        specific("coaching-unmeasured", coaching, "P")
        specific("coaching-empty", sub("P>X ", "", coaching), "P")
        specific("alternative-adjustments", "A>X A>B B>Y X>Y")
        specific("four-minimal-sets", "A>X A>B B>Y C>X C>D D>Y X>Y")
        specific("joint-confounders", "A>X A>Y B>X B>Y X>Y")
        specific("latent-parent-measured-blocker", "A>X A>B B>Y X>Y", "A")
        specific("latent-confounder", "A>X A>Y X>Y", "A")
        specific("collider-descendant", "A>X A>C B>C B>Y C>D D>E X>Y")
        specific("latent-collider-parents", "A>X A>C B>C B>Y C>D D>E X>Y", c("A","B"))
        specific("mediator-descendant", "X>M M>Y M>D D>E")
        specific("latent-mediator", "X>M M>Y M>D D>E", "M")
        specific("exposure-child-only", "X>Y X>D D>E")
        specific("outcome-child-only", "X>Y Y>D D>E")
        specific("disconnected-outcome", "X>A A>B C>D", extra=c("Y","E"))
        specific("reverse-path", "Y>A A>B B>X")
        specific("disconnected-cycle", "X>Y A>B B>C C>A")
        specific("self-loop", "X>Y A>A")
        specific("exposure-self-loop", "X>X X>Y")
        specific("outcome-self-loop", "Y>Y X>Y")
        specific("latent-self-loop", "X>Y U>U", "U")
        # All directed graphs on 3 and 4 labelled vertices without self-loops, including
        # reciprocal arrows. For every DAG, test every hidden subset of non-endpoints too.
        for (n in 3:4) {
            labels <- c("X","Y", LETTERS[seq_len(n-2L)])
            possible <- which(row(diag(n)) != col(diag(n)), arr.ind=TRUE)
            dagCount <- 0L
            for (mask in 0:(2^nrow(possible)-1L)) {
                included <- as.logical(intToBits(mask)[seq_len(nrow(possible))])
                from <- labels[possible[included,1L]]
                to <- labels[possible[included,2L]]
                id <- paste0("labelled-", n, "-", mask)
                if (fixture(id, paste0("labelled-",n), labels, from, to)) {
                    dagCount <- dagCount + 1L
                    for (hidden in subsets(labels[-(1:2)])[-1L]) {
                        fixture(paste(id,paste(hidden, collapse=""),sep="-"), paste0("latent-",n),
                                labels, from, to, hidden)
                    }
                }
            }
            stopifnot(dagCount == c(25L,543L)[n-2L])
            cat(n, "labelled vertices,", dagCount, "distinct acyclic structures\n")
        }
        RNGversion("4.0.0")
        set.seed(22122026L)
        # Random topological order, several edge densities, with and without latent variables.
        for (n in 5:8) {
            labels <- c("X","Y", LETTERS[seq_len(n-2L)])
            possible <- which(upper.tri(diag(n)), arr.ind=TRUE)
            seen <- character()
            while (length(seen) < 128L) {
                index <- length(seen)+1L
                order <- sample(labels)
                density <- c(.15,.3,.45,.6,.8)[(index-1L)%%5L+1L]
                kept <- runif(nrow(possible)) < density
                from <- order[possible[kept,1L]]
                to <- order[possible[kept,2L]]
                hidden <- sample(labels[-(1:2)], size=(index-1L)%%3L)
                signature <- paste(c(sort(paste(from,to,sep=">")), "|", sort(hidden)),collapse=" ")
                if (signature %in% seen) next
                seen <- c(seen,signature)
                fixture(paste0("seeded-",n,"-",index), paste0("seeded-",n), labels, from, to, hidden)
            }
        }
    }
    print(counts)
    cat("Elapsed seconds", proc.time()[["elapsed"]] - start, "\n")
}
args <- commandArgs(trailingOnly=TRUE)
if (length(args)<1L || length(args)>2L || (length(args)==2L && args[2L]!="--bounds"))
    stop("Usage: Rscript --vanilla benchmark.R dagitty.ndjson [--bounds]")
run(args[[1L]], length(args)==2L)
