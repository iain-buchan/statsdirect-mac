"""First-use setup checks without downloading packages or changing user libraries."""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
SCRIPT = ROOT / "Content/R/console-setup.R"
RSCRIPT = os.environ.get("R_SCRIPT") or shutil.which("Rscript")
import sys
sys.path.insert(0, str(ROOT / "Tests"))
from r_runtime import own_r_library, test_r_library
# The tests' own library, as Scripts/prepare-r-console-svg.sh prepares it (reliability audit T1).
PRIVATE_LIBRARY = own_r_library(os.environ["STATSDIRECT_CONSOLE_R_LIBRARY"]) if os.environ.get("STATSDIRECT_CONSOLE_R_LIBRARY") else test_r_library()


@unittest.skipUnless(RSCRIPT, "Rscript is not installed")
class RConsoleSetupTests(unittest.TestCase):
    def run_setup(self, *args, env=None):
        return subprocess.run(
            [RSCRIPT, "--vanilla", str(SCRIPT), *map(str, args)],
            capture_output=True, text=True, timeout=30, env=env)

    def test_functional_private_library_probe_does_not_modify_packages(self):
        if not PRIVATE_LIBRARY.is_dir():
            self.skipTest("The private chart library has not been prepared")
        before = sorted(p.relative_to(PRIVATE_LIBRARY).as_posix()
                        for p in PRIVATE_LIBRARY.rglob("*"))
        result = self.run_setup("--probe", PRIVATE_LIBRARY)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertIn("STATSDIRECT_CONSOLE_READY svglite=", result.stdout)
        self.assertEqual(before, sorted(p.relative_to(PRIVATE_LIBRARY).as_posix()
                                       for p in PRIVATE_LIBRARY.rglob("*")))

    def test_probe_never_installs_into_empty_or_default_user_library(self):
        with tempfile.TemporaryDirectory(prefix="statsdirect-r-setup-") as parent:
            private = Path(parent) / "private"; private.mkdir()
            user = Path(parent) / "user"; user.mkdir()
            sentinel = user / "keep.txt"; sentinel.write_text("user library is unchanged")
            environment = {**os.environ, "R_LIBS_USER": str(user)}
            result = self.run_setup("--probe", private, env=environment)
            # A system R library may already supply compatible chart support.
            self.assertIn(result.returncode, (0, 23), result.stdout + result.stderr)
            self.assertEqual(list(private.iterdir()), [])
            self.assertEqual(list(user.iterdir()), [sentinel])
            self.assertEqual(sentinel.read_text(), "user library is unchanged")

    def test_only_explicit_ai_dependencies_use_the_personal_library(self):
        expression = """
          helper <- commandArgs(trailingOnly = TRUE)[[1L]]
          prepare <- source(helper, local = new.env(parent = baseenv()))$value
          calls <- character()
          binary <- function(...) {
            inputs <- list(...)
            stopifnot(startsWith(inputs$contriburl, "https://cran.r-project.org/"),
                      identical(inputs$method, "libcurl"))
            matrix(nrow = 1, ncol = 0, dimnames = list("StatsDirectBinaryFixture", NULL))
          }
          install <- function(package, lib, repos, type, dependencies, method, ...) {
            stopifnot(identical(lib, Sys.getenv("R_LIBS_USER")),
                      identical(repos, "https://cran.r-project.org"),
                      identical(method, "libcurl"), is.na(dependencies))
            calls <<- c(calls, paste(package, type))
            if (package == "StatsDirectFailureFixture") stop("test compiler is unavailable")
            if (package == "StatsDirectAbsentFixture") return(invisible())
            path <- file.path(lib, package)
            dir.create(path)
            writeLines(c(paste("Package:", package), "Version: 1.0.0"), file.path(path, "DESCRIPTION"))
          }
          run <- function(text) {
            for (expr in parse(text = text)) {
              call <- as.call(list(prepare, expr, install = install, available = binary))
              eval(call)
            }
          }
          run(paste("# install.packages('NoCommentA')",
                    "library(stats)",
                    "requireNamespace('NoProbeE')",
                    "quote(library(NoQuotedC))",
                    "'library(NoStringB)'",
                    "if (FALSE) library(NoBranchD)",
                    "require(dynamic, character.only = TRUE)",
                    "library(NonDefaultLib, lib.loc = tempdir())", sep = "\\n"))
          stopifnot(length(calls) == 0L, !dir.exists(Sys.getenv("R_LIBS_USER")))
          starting_paths <- .libPaths()
          run("suppressPackageStartupMessages(base::library(StatsDirectBinaryFixture))")
          .libPaths(starting_paths)
          stopifnot(!normalizePath(Sys.getenv("R_LIBS_USER")) %in% .libPaths())
          run("require('StatsDirectBinaryFixture', character.only = TRUE)")
          stopifnot(length(calls) == 1L, normalizePath(Sys.getenv("R_LIBS_USER")) %in% .libPaths())
          run("answer <- StatsDirectSourceFixture::some_function(1)")
          stopifnot(identical(calls, c(paste("StatsDirectBinaryFixture", .Platform$pkgType),
                                      "StatsDirectSourceFixture source")))
          failed <- tryCatch(run("library(StatsDirectFailureFixture)"), error = conditionMessage)
          stopifnot(grepl("StatsDirectFailureFixture", failed), grepl("test compiler is unavailable", failed))
          absent <- tryCatch(run("require(StatsDirectAbsentFixture)"), error = conditionMessage)
          stopifnot(grepl("installation did not complete", absent))
          cat("AI package checks passed\\n")
        """
        with tempfile.TemporaryDirectory(prefix="statsdirect-ai-r-packages-") as folder:
            environment = {**os.environ, "R_LIBS_USER": str(Path(folder) / "r-library")}
            result = subprocess.run(
                [RSCRIPT, "--vanilla", "-e", expression, str(SCRIPT.with_name("script-packages.R"))],
                capture_output=True, text=True, timeout=30, env=environment)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn("AI package checks passed", result.stdout)

    def test_canonical_cran_guard_prepares_and_loads_the_package_once(self):
        expression = """
          args <- commandArgs(trailingOnly = TRUE)
          prepare <- source(args[[1L]], local = new.env(parent = baseenv()))$value
          installed <- character()
          available <- function(...) matrix(nrow = 0, ncol = 0)
          install <- function(package, lib, repos, type, ...) {
            stopifnot(package == "StatsDirectGuardFixture", type == "source",
                      repos == "https://cran.r-project.org", lib == Sys.getenv("R_LIBS_USER"))
            installed <<- c(installed, package)
            utils::install.packages(args[[2L]], lib = lib, repos = NULL, type = "source", quiet = TRUE)
          }
          run <- function(text, evaluate = TRUE) {
            expr <- parse(text = text)[[1L]]
            eval(as.call(list(prepare, expr, install = install, available = available)), .GlobalEnv)
            if (evaluate) {
              stopifnot(requireNamespace("StatsDirectGuardFixture", quietly = TRUE))
              eval(expr, .GlobalEnv)
            }
          }
          run("if (!requireNamespace('MissingA', quietly=TRUE)) utils::install.packages('MissingB', repos='https://cran.r-project.org')", FALSE)
          run("if (!requireNamespace('MissingA', quietly=TRUE)) utils::install.packages('MissingA', repos='https://example.com')", FALSE)
          run("if (!requireNamespace('MissingA', quietly=TRUE)) { message('custom'); utils::install.packages('MissingA', repos='https://cran.r-project.org') }", FALSE)
          run("if (!requireNamespace('MissingA', quietly=TRUE, lib.loc=tempdir())) utils::install.packages('MissingA', repos='https://cran.r-project.org')", FALSE)
          run("if (!requireNamespace('MissingA', quietly=getOption('quiet'))) utils::install.packages('MissingA', repos='https://cran.r-project.org')", FALSE)
          stopifnot(length(installed) == 0L, !requireNamespace("StatsDirectGuardFixture", quietly = TRUE))
          run("if (!base::requireNamespace('StatsDirectGuardFixture', quietly=TRUE)) { utils::install.packages('StatsDirectGuardFixture', repos='https://cran.r-project.org') }")
          run("if (!requireNamespace('StatsDirectGuardFixture', quietly=TRUE)) utils::install.packages('StatsDirectGuardFixture', repos='https://cloud.r-project.org')")
          stopifnot(identical(installed, "StatsDirectGuardFixture"),
                    identical(StatsDirectGuardFixture::answer(), 42L))
          cat("AI guarded install checks passed\\n")
        """
        with tempfile.TemporaryDirectory(prefix="statsdirect-ai-r-guard-") as folder:
            root = Path(folder)
            package = root / "StatsDirectGuardFixture"
            (package / "R").mkdir(parents=True)
            (package / "DESCRIPTION").write_text(
                "Package: StatsDirectGuardFixture\n"
                "Version: 1.0.0\n"
                "Title: StatsDirect Guard Test\n"
                "Description: Test package for the StatsDirect R guard.\n"
                "License: GPL-3\n"
                "Author: StatsDirect Tests\n"
                "Maintainer: StatsDirect Tests <test@example.com>\n",
                encoding="utf-8")
            (package / "NAMESPACE").write_text("export(answer)\n", encoding="utf-8")
            (package / "R" / "answer.R").write_text("answer <- function() 42L\n", encoding="utf-8")
            environment = {**os.environ, "R_LIBS_USER": str(root / "r-library")}
            result = subprocess.run(
                [RSCRIPT, "--vanilla", "-e", expression, str(SCRIPT.with_name("script-packages.R")), str(package)],
                cwd=root, capture_output=True, text=True, timeout=40, env=environment)
            self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
            self.assertIn("AI guarded install checks passed", result.stdout)

    def test_invalid_mode_fails_without_starting_installation(self):
        with tempfile.TemporaryDirectory(prefix="statsdirect-r-setup-") as folder:
            result = self.run_setup("--unknown", folder)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("Invalid R chart setup request", result.stderr)
            self.assertEqual(list(Path(folder).iterdir()), [])

    def test_install_requires_a_private_staging_directory(self):
        with tempfile.TemporaryDirectory(prefix="statsdirect-r-setup-") as folder:
            result = self.run_setup("--install", folder)
            self.assertNotEqual(result.returncode, 0)
            self.assertTrue("Missing private setup directory" in result.stderr
                            or "requires the Mac version of R" in result.stderr,
                            result.stderr)
            self.assertEqual(list(Path(folder).iterdir()), [])

    def test_intel_r_metadata_requests_native_install_before_package_work(self):
        with tempfile.TemporaryDirectory(prefix="statsdirect-r-setup-") as folder:
            expression = """
              args <- commandArgs(trailingOnly=TRUE)
              commandArgs <- function(trailingOnly=FALSE) {
                if (trailingOnly) args[-1L] else base::commandArgs(FALSE)
              }
              R.version <- base::R.version
              R.version$arch <- "x86_64"
              source(args[[1L]])
            """
            result = subprocess.run(
                [RSCRIPT, "--vanilla", "-e", expression, str(SCRIPT), "--probe", folder],
                capture_output=True, text=True, timeout=30)
            if os.uname().sysname != "Darwin":
                self.skipTest("Mac architecture guard")
            self.assertEqual(result.returncode, 24, result.stdout + result.stderr)
            self.assertIn("native Apple Silicon R", result.stderr)
            self.assertEqual(list(Path(folder).iterdir()), [])


if __name__ == "__main__":
    unittest.main()
