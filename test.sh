#!/bin/bash
# Full engine, R comparison and browser model regression suite.
set -euo pipefail
cd "$(dirname "$0")"
# The tests' R folders and packages, in the build area (reliability audit T1).
source Scripts/test-r-folders.sh
bash Tests/test-r-folders.sh
python3 -c 'import sys;sys.path.insert(0,"Tests");from r_runtime import rscript;print("R comparisons:",rscript())'
clang++ -std=c++17 -arch arm64 Tests/bridge-driver.cpp -o Tests/bridge-driver
clang++ -std=c++17 -arch arm64 Tests/operation-driver.cpp -o Tests/operation-driver
clang++ -std=c++17 -arch arm64 Tests/engine-driver.cpp -o Tests/engine-driver
bash Scripts/test-form-descriptors.sh
export STATSDIRECT_FORM_TRACE="$(mktemp -d "$PWD/.build/form-trace.XXXXXX")"
for test in managed_scripts engine agreement menu data_graphics graphics_options sessions analysis_defaults form_contracts form_branches form_follow_ons upstream_update distribution_update core_5_0_13 core_2026_09_30 distribution_menu beta_feedback follow_on follow_on_numerics group_identifier grouped_range_parity write_back shared_engine_update pr6_replay weighted_refit missing_fits duplicate_predictor_replay predictor_rows trailing_worksheet_rows selections_end_together meta_missing_studies posthoc_meta models_539 regression_limits meta_review_539 recipes_539 padded_record_reread no_missing_identifiers kappa_padded_raters engine_5310 help_examples help_regression_r r_operations charts funnel_plot box_whisker acquisition_record visible_record chart_replay recipe_regressions recipe_by_record dose_response_replay chart_recipe_regressions distributions learning_examples measurement_check date_columns date_intervals data_forms group_names worked_out; do
  python3 "Tests/test_${test}.py"
done
python3 Tests/test_form_coverage.py
python3 Tests/test_combined_forms.py
# A selection that does not fit an earlier one (a two-way repeat, covariance outcomes, grouped ranges) is asked for again in Windows's words.
python3 Tests/test_two_way_repeats.py
python3 Tests/test_covariance_pairs.py
# Random worksheets and selections: the numbers of an analysis are those of the cells that were selected, whatever they hold and whatever is hidden.
python3 Tests/test_random_selections.py
# The engine's record of a run and the R scripts its writer makes from it (the statsdirect_r_script entry), run in R against the engine's results.
python3 Tests/test_run_record.py Tests/operation-driver Tests/engine-driver
# The worksheets' formula engine against the recorded answers of Excel and R. GitHub runs it as a step of its own.
if [[ -z "${GITHUB_ACTIONS:-}" ]]; then FormulaEngine/test.sh; fi
# R session files (.sdrsession): the engine's writer and reader, and the reader's refusals.
python3 Tests/test_r_session_file.py Tests/engine-driver
# Search and Replace, and columns with blank cells, from the page's read of a worksheet through the engine to the page's cells.
if command -v node >/dev/null 2>&1; then for test in search-in-place first-row-blank saved-fits; do node "Tests/$test.mjs" Tests/operation-driver FullEngine/publish/StatsDirectEngine.dylib; done; fi
if command -v node >/dev/null 2>&1; then STATSDIRECT_CONTENT_ROOT="$PWD/Content" STATSDIRECT_LEARN_ARCHIVE="$PWD/Docs/Learn/bank.mjs" node --import ./Learn/test-register.mjs --test Grid/*.test.mjs Learn/Upstream/Learning/*.test.mjs Learn/*.test.mjs Report/*.test.mjs Tests/r-console-ui.test.mjs Tests/r-console-recovery.test.mjs; fi
