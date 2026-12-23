#!/bin/bash
# ci-scope.sh EVENT: says whether a hosted run needs the groups of tests. It prints "tests=run" or "tests=skip" for
# the workflow, and the reason on standard error. The tests are skipped in two cases only, where nothing that is built
# or tested has changed:
#
#   1. A pull request that changes nothing but the records named in `record` below.
#   2. A push to main that is the merge of a pull request whose head has the same tree as the merge and has already
#      passed the required check `mac`: the same files were checked as the head of that pull request.
#
# Anything else, and anything this script cannot establish (an unknown event, a failed command, no answer from GitHub),
# runs every group. `ci-scope.sh check` tests the rule for records on fixed lists.
set -u

# A record is a file that no build step and no test reads. Add a path only after checking that: many other .md files
# are inputs (Docs/Learn/README.md is hashed by the Tutor publication, for one).
record() {
  case "$1" in
    Tests/verification.md|README.md|Tests/GraphicalModels/README.md) return 0 ;;
  esac
  return 1
}

# Paths on standard input, one per line: true when there is at least one and every one is a record.
records_only() {
  local count=0 path
  while IFS= read -r path; do
    [[ -z $path ]] && continue
    record "$path" || return 1
    count=$((count + 1))
  done
  [[ $count -gt 0 ]]
}

decide() { echo "$2" >&2; echo "tests=$1"; exit 0; }

case "${1:-}" in
  check)
    bad=0
    expect() { # expected answer (0 or 1), then the paths
      local want="$1"; shift
      printf '%s\n' "$@" | records_only; local got=$?
      [[ $got -eq $want ]] || { echo "FAIL: [$*] gave $got, expected $want" >&2; bad=1; }
    }
    expect 0 Tests/verification.md
    expect 0 Tests/verification.md README.md Tests/GraphicalModels/README.md
    expect 1 ''
    expect 1 Tests/verification.md Tests/follow-on-workflow-driver.swift
    expect 1 Tests/verification.md .github/workflows/ci.yml
    expect 1 Docs/Learn/README.md
    expect 1 Content/Help/README.md
    expect 1 Tests/verification.md.py
    expect 1 Sources/README.md
    expect 1 "Tests/verification.md " 
    expect 1 Scripts/ci-scope.sh
    [[ $bad -eq 0 ]] && echo "PASS: the rule for records"
    exit $bad ;;

  pull_request)
    # The checkout is the merge of the base (first parent) and the pull request's head.
    changed=$(git diff --name-only --no-renames HEAD^1 HEAD) || decide run "The changed files could not be listed: every group runs."
    if printf '%s\n' "$changed" | records_only; then
      decide skip "Only records changed ($(printf '%s' "$changed" | tr '\n' ' ')): no group of tests is needed."
    fi
    decide run "Files that are built or tested changed: every group runs." ;;

  push)
    head=$(git rev-parse --verify --quiet 'HEAD^2') || decide run "Not a merge: every group runs."
    [[ $(git rev-parse 'HEAD^{tree}') == $(git rev-parse 'HEAD^2^{tree}') ]] || decide run "The merge differs from the pull request's head: every group runs."
    # The required check on the head: every latest run of it must have passed, and there must be one.
    answer=$(gh api "repos/${GITHUB_REPOSITORY}/commits/${head}/check-runs?check_name=mac&filter=latest&per_page=100" \
      --jq '[.check_runs[] | select(.app.slug == "github-actions") | .conclusion] | if length > 0 and all(. == "success") then "passed" else "not passed" end' 2>/dev/null) \
      || decide run "GitHub did not say whether the pull request's head passed: every group runs."
    [[ $answer == passed ]] || decide run "The pull request's head ${head} has no passed check: every group runs."
    decide skip "This merge has the same files as ${head}, which passed the required check: no group of tests is needed." ;;
esac
decide run "Event '${1:-}': every group runs."
