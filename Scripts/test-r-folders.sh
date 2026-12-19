# Sourced by the test scripts (through native-build-flags.sh, and by the launchers that prepare R first) and by test.sh. Reliability
# audit T1: every test's R keeps its run folders, its session folders and its package library in one folder in the build area,
# never in StatsDirect's own folder in this account's Application Support. A suite that wants a folder of its own sets
# STATSDIRECT_R_FOLDER first; a path that leads into StatsDirect's own folder, or into its R Library wherever that is, is refused.
# The packages the tests need stay in that folder's R Library, an explicit cache: a first run copies, read-only and with links
# followed, those StatsDirect has already installed for this account, so that none is downloaded again; a fresh runner installs
# them as before.
statsdirect_tests_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)"
export STATSDIRECT_R_FOLDER="${STATSDIRECT_R_FOLDER:-$statsdirect_tests_root/.build/R data folder}"
# A path with its deepest existing folder resolved, links included, so that a folder not yet made is judged before it is made.
statsdirect_resolve() {
  local path="$1" rest=""
  while [[ ! -d "$path" ]]; do rest="/$(basename "$path")$rest"; path="$(dirname "$path")"; done
  printf '%s%s\n' "$(cd "$path" && pwd -P)" "$rest"
}
statsdirect_identity() { [[ -d "$1" ]] && stat -L -f '%d:%i' "$1"; }
statsdirect_lower() { printf '%s' "$1" | tr '[:upper:]' '[:lower:]'; }
# StatsDirect's own R folder and its R Library: by identity where they exist, so that another spelling on a disk that ignores case,
# or a link, is the same folder; and by name in any case, so that a folder not yet made is refused too.
statsdirect_account_r_folder="$HOME/Library/Application Support/StatsDirect Viewer"
statsdirect_protected_ids=() statsdirect_protected_names=()
for statsdirect_path in "$statsdirect_account_r_folder" "$statsdirect_account_r_folder/R Library"; do
  if statsdirect_id="$(statsdirect_identity "$statsdirect_path")"; then statsdirect_protected_ids+=("$statsdirect_id"); fi
  statsdirect_protected_names+=("$(statsdirect_lower "$(statsdirect_resolve "$statsdirect_path")")/")
done
# Whether a path is, or leads into, one of them: its whole name, then every existing folder on its way up.
statsdirect_reaches_account() {
  local name ancestor id protected
  name="$(statsdirect_lower "$(statsdirect_resolve "$1")")/"
  for protected in ${statsdirect_protected_names[@]+"${statsdirect_protected_names[@]}"}; do
    case "$name" in "$protected"*) return 0 ;; esac
  done
  ancestor="$1"
  while [[ ! -d "$ancestor" ]]; do ancestor="$(dirname "$ancestor")"; done
  ancestor="$(cd "$ancestor" && pwd -P)"
  while :; do
    id="$(statsdirect_identity "$ancestor")"
    for protected in ${statsdirect_protected_ids[@]+"${statsdirect_protected_ids[@]}"}; do [[ "$id" == "$protected" ]] && return 0; done
    [[ "$ancestor" == / ]] && return 1
    ancestor="$(dirname "$ancestor")"
  done
}
for statsdirect_path in "$STATSDIRECT_R_FOLDER" "$STATSDIRECT_R_FOLDER/R Library" "${STATSDIRECT_CONSOLE_R_LIBRARY:-}" "${STATSDIRECT_R_LIBRARY:-}" "${STATSDIRECT_R_WORKING_FOLDER:-}"; do
  [[ -n "$statsdirect_path" ]] || continue
  if statsdirect_reaches_account "$statsdirect_path"; then
    echo "A test may not use StatsDirect's own R folder ($statsdirect_path). Set STATSDIRECT_R_FOLDER to a folder of its own." >&2
    exit 1
  fi
done
mkdir -p "$STATSDIRECT_R_FOLDER/R Library" || exit 1
if [[ -d "$statsdirect_account_r_folder/R Library" && -z "$(ls -A "$STATSDIRECT_R_FOLDER/R Library")" ]]; then
  cp -RLp "$statsdirect_account_r_folder/R Library/." "$STATSDIRECT_R_FOLDER/R Library/" || { echo "The tests' R library could not be filled." >&2; exit 1; }
  echo "The tests' R library was filled with a copy of the packages StatsDirect has installed: $STATSDIRECT_R_FOLDER/R Library" >&2
fi
# Nothing in the tests' R folder may lead back into StatsDirect's own, a link left by an earlier copy included.
while IFS= read -r -d '' statsdirect_link; do
  statsdirect_target="$(readlink -f "$statsdirect_link" 2>/dev/null || true)"
  if [[ -n "$statsdirect_target" ]] && statsdirect_reaches_account "$statsdirect_target"; then
    echo "The tests' R folder has a link into StatsDirect's own R folder: $statsdirect_link. Remove it and run again." >&2
    exit 1
  fi
done < <(find "$STATSDIRECT_R_FOLDER" -type l -print0 2>/dev/null)
