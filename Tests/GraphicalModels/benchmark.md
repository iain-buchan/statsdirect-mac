# Graphical models benchmark

Run from the Mac repository root. `benchmark.R` generates synthetic graphs in R and saves DAGitty's answers. `benchmark.mjs` tests the same module the editor uses and performs a separate simple-path calculation. Only the benchmark requires R or DAGitty. The generated fixtures and package library stay outside the app.

## Reproduction

Use a disposable R library. The installation step needs access to CRAN. With an existing isolated library containing the packages, set `R_LIBS_USER` to it and skip installation.

```sh
work="$(mktemp -d)"
export R_LIBS_USER="$work/library"
mkdir "$R_LIBS_USER"
Rscript --vanilla -e 'install.packages(c("dagitty", "jsonlite"), lib=Sys.getenv("R_LIBS_USER"), repos="https://cloud.r-project.org", type="binary")'
```

Both tests run offline with local data. The second test enumerates 81,920 possible adjustment sets and takes longer. Preserve the JSON Lines files to replay the same comparisons with a subsequent editor build.

```sh
tests=Tests/GraphicalModels
Rscript --vanilla "$tests/benchmark.R" "$work/dagitty.ndjson"
node "$tests/benchmark.mjs" "$work/dagitty.ndjson"
Rscript --vanilla "$tests/benchmark.R" "$work/bounds.ndjson" --bounds
node "$tests/benchmark.mjs" "$work/bounds.ndjson"
```

The comparison logs the SHA-256 digests of the graph module and oracle, counts by fixture family, and the first discrepancies. It exits unsuccessfully on a discrepancy. The optional `--oracle-only` flag on the Node command skips loading the editor and cross-checks the R output with the test-only path calculation.

## Scope

The tested Mac environment used R 4.6.1 on Apple silicon, dagitty 0.3-4, V8 8.3.0, jsonlite 2.0.0 and Node 24.24.0. X is the measured cause and Y the measured effect. Each case asks about the total effect. Test IDs and counts refer to independently generated Mac fixtures. The larger random samples use seed 22122026, with 128 graphs at each size from 5 to 8 nodes.

| Main fixtures | Cases | Acyclic | Candidate sets |
| --- | ---: | ---: | ---: |
| Coaching variants, alternatives, mediators, colliders, descendants, disconnected cycles and self-loops | 22 | 16 | 139 |
| All directed graphs on three labelled vertices without self-loops | 64 | 25 | 50 |
| All directed graphs on four labelled vertices without self-loops | 4,096 | 543 | 2,172 |
| Each small DAG with every nonempty subset of its non-endpoints made latent | 1,654 | 1,654 | 2,740 |
| Seeded DAGs including latent variables | 512 | 512 | 9,000 |
| Total | 6,348 | 2,750 | 14,101 |

R checks both `isAcyclic` and `findCycle`, alongside independent elimination of root nodes. The comparator checks that each reported loop is a closed route made of real directed edges. Several different loops can be correct. Cyclic diagrams must suspend inference.

For each DAG, R calls `adjustmentSets(type="minimal", effect="total")` and `isAdjustmentSet` on every subset of measured variables other than X and Y. It distinguishes an empty collection from a collection containing the empty set. The comparator also derives the inclusion-minimal sets from all accepted subsets. It checks equality irrespective of display order.

The independent path test visits every simple path connecting the endpoints. It excludes adjustment for any non-exposure variable on a directed causal path or its descendants. It tests whether any noncausal path is open by checking each noncollider and each collider or its descendants against the proposed set. In the main fixtures it also checks the editor's path IDs, causal classification, open status and collider IDs for each displayed path under each proposed set.

The two extra limit graphs each consist of independent paths of the form X ← Aᵢ → Bᵢ → Y. Seven paths give 128 minimal choices and eight give 256. The editor should display all 128 in the first case and a distinct subset of 128 with a truncation notice in the second. The comparator tests every proposed subset against R and checks that each minimal choice, including those outside the displayed list, is accepted in the editor's analysis.
