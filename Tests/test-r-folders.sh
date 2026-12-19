#!/bin/bash
# Reliability audit T1: the tests' R folder is in the build area, and one that is, or leads into, StatsDirect's own R folder or its
# R Library is refused before anything is made there, in the shell and in Python. The refusals are checked against a stand-in home
# with a dummy package, so that nothing of this account is read or changed; the default folder is checked with this account's home.
set -uo pipefail
cd "$(dirname "$0")/.."
root="$(pwd -P)"
mkdir -p "$root/.build" || { echo "FAIL: the build folder could not be made"; exit 1; }
work="$(mktemp -d "$root/.build/r-folders-check.XXXXXX")" && [[ -n "$work" && -d "$work" ]] || { echo "FAIL: no folder for the check"; exit 1; }
trap 'rm -rf "$work"' EXIT
home="$work/home"; account="$home/Library/Application Support/StatsDirect Viewer"; shared="$work/shared library"
mkdir -p "$account" "$shared/dummy/R" || exit 1
printf 'dummy <- 1\n' > "$shared/dummy/R/dummy.R"
ln -s "$shared" "$account/R Library"                 # the account's R Library is itself a link to a folder outside it
ln -s "$shared/dummy/R" "$shared/dummy/R-link"       # and a package in it has a link of its own
ln -s "$account" "$work/linked"
# refused SETTING...: the guard, given those settings and the stand-in home, refuses to run
refused() {
  ( export HOME="$home"; unset STATSDIRECT_R_FOLDER STATSDIRECT_CONSOLE_R_LIBRARY STATSDIRECT_R_LIBRARY STATSDIRECT_R_WORKING_FOLDER
    for setting in "$@"; do export "$setting"; done
    source Scripts/test-r-folders.sh ) >/dev/null 2>&1 && return 1
  return 0
}
python_refuses() { ! HOME="$home" python3 -I -c 'import sys; sys.path.insert(0, "Tests"); import r_runtime; r_runtime.outside_account_r_folder(sys.argv[1])' "$1" >/dev/null 2>&1; }
# A library the Python tests use, by its folder (STATSDIRECT_R_FOLDER) or named outright (STATSDIRECT_R_LIBRARY and the console's).
python_library_refused() { ! HOME="$home" STATSDIRECT_R_FOLDER="$1" python3 -I -c 'import sys; sys.path.insert(0, "Tests"); import r_runtime; r_runtime.test_r_library()' >/dev/null 2>&1; }
python_named_library_refused() { ! HOME="$home" python3 -I -c 'import sys; sys.path.insert(0, "Tests"); import r_runtime; r_runtime.own_r_library(sys.argv[1])' "$1" >/dev/null 2>&1; }
lower="$(printf '%s' "$account" | tr '[:upper:]' '[:lower:]')"
fail() { echo "FAIL: $1"; exit 1; }
refused "STATSDIRECT_R_FOLDER=$account/Reliability check" || fail "a folder inside StatsDirect's own R folder was accepted"
[[ ! -e "$account/Reliability check" ]] || fail "the refused folder was made"
refused "STATSDIRECT_R_FOLDER=$lower/check" || fail "StatsDirect's own R folder spelt in lower case was accepted"
refused "STATSDIRECT_R_FOLDER=$work/linked" || fail "a link to StatsDirect's own R folder was accepted"
refused "STATSDIRECT_R_FOLDER=$work/other" "STATSDIRECT_CONSOLE_R_LIBRARY=$work/linked/R Library" || fail "a console library through a link was accepted"
refused "STATSDIRECT_R_FOLDER=$work/other" "STATSDIRECT_R_LIBRARY=$shared" || fail "the folder StatsDirect's R Library links to was accepted"
refused "STATSDIRECT_R_FOLDER=$work/other" "STATSDIRECT_R_LIBRARY=$shared/dummy" || fail "a folder inside the one StatsDirect's R Library links to was accepted"
refused "STATSDIRECT_R_FOLDER=$work/other" "STATSDIRECT_R_WORKING_FOLDER=$work/linked/work" || fail "an R working folder inside StatsDirect's own was accepted"
for path in "$account/check" "$lower/check" "$work/linked" "$shared/dummy"; do python_refuses "$path" || fail "Python accepted $path"; done
! python_refuses "$work/other" || fail "Python refused an ordinary folder"
# A first run copies the account's packages with links followed, so that nothing in the tests' folder leads back into them.
( export HOME="$home" STATSDIRECT_R_FOLDER="$work/tests folder"; unset STATSDIRECT_CONSOLE_R_LIBRARY STATSDIRECT_R_LIBRARY STATSDIRECT_R_WORKING_FOLDER
  source Scripts/test-r-folders.sh ) >/dev/null 2>&1 || fail "an ordinary tests' folder was refused"
[[ -f "$work/tests folder/R Library/dummy/R-link/dummy.R" && -z "$(find "$work/tests folder" -type l)" ]] || fail "the copied library kept a link or lost a file"
# A link left in the tests' folder that leads back is refused.
mkdir -p "$work/old folder/R Library" && ln -s "$shared/dummy" "$work/old folder/R Library/dummy"
refused "STATSDIRECT_R_FOLDER=$work/old folder" || fail "a tests' folder with a link back into StatsDirect's R Library was accepted"
# Python looks for the same links before it uses a library (Codex's retest): the default and one named outright; a library without
# them is accepted.
python_library_refused "$work/old folder" || fail "Python used a tests' library with a package linked back into StatsDirect's R Library"
python_named_library_refused "$work/old folder/R Library" || fail "Python used a named library with a package linked back into StatsDirect's R Library"
mkdir -p "$work/deep folder/R Library/pkg/R" && ln -s "$account/R Library" "$work/deep folder/R Library/pkg/R/back"
python_named_library_refused "$work/deep folder/R Library" || fail "Python used a library with a link back deep inside a package"
! python_library_refused "$work/tests folder" || fail "Python refused the copied tests' library"
! python_named_library_refused "$work/tests folder/R Library" || fail "Python refused a named library without links back"
folder="$(unset STATSDIRECT_R_FOLDER STATSDIRECT_CONSOLE_R_LIBRARY STATSDIRECT_R_LIBRARY; source Scripts/test-r-folders.sh 2>/dev/null; echo "$STATSDIRECT_R_FOLDER")"
[[ "$folder" == "$root/.build/R data folder" && -d "$folder/R Library" ]] || fail "the tests' R folder is $folder"
echo "PASS: reliability audit T1: the tests' R folder is in the build area; a folder in StatsDirect's own R folder (in any case, through a link, or where its R Library leads), a console library, R library or working folder there, and a tests' folder with a link back are refused in the shell and in Python before anything is made; Python also refuses a library, its own or one named, holding a link back anywhere inside it; a first copy of the packages follows links"
