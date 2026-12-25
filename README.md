# StatsDirect for Mac

A native macOS preview of StatsDirect, using the [Windows calculation engine](https://github.com/iain-buchan/statsdirect) with tabbed worksheets, analyses, reports and R sessions, plus offline help that docks beside your work or opens in its own window.

## Download

**[Download the latest Mac release](https://www.statsdirect.com/download.aspx)** — Apple Silicon, macOS 14 or later.

Expand the application ZIP and move **StatsDirect.app** to Applications. From version 1.1.2, StatsDirect checks for a stable release at each launch while **StatsDirect → Automatically Check for Updates** is ticked, and asks, as the Windows program does, whether to close and install the new version. **Install Now** downloads and verifies the update, quits in the normal way (asking about unsaved work) and reopens StatsDirect. You can also check from **Help → Check for Updates** or download an update through your browser.

Upgrading from 0.3.18 or earlier: after saving work and quitting the old app, remove **StatsDirect Viewer.app** from Applications to avoid keeping both names. Your existing settings and learning records are retained.

## Get started

Open your data with **File → Open**, or choose **Help → Example workbook**, then select a method from **Analysis**.

- Open Excel workbooks (`.xlsx`, `.xls`, `.xlsb`, `.xlsm` and templates), including password-protected files. Save data as `.xlsx`, CSV or R files.
- Keep results together in an editable report with SVG charts; open legacy RTF reports and save as HTML, PDF or Word documents.
- Source builds can export reports as Jupyter notebooks and reopen StatsDirect notebooks into new report, data and R script tabs. Imported R code runs only when requested.
- Choose **Continue in R** from a report's toolbar or context menu to open and run its editable script, or **File → New R Session** to start your own. Script and Console views share an interactive workspace, with SVG charts and guided R setup. **Open in R (R+)** opens the script in RStudio or R.app.
- **File → Save R Session** keeps an R console in one file (`.sdrsession`): the script, the Console's output and charts, R's variables and the names of the loaded packages. The same file opens in StatsDirect for Windows and for Mac; opening it runs nothing again.
- The script toolbar's **AI** icon opens a conversation beside your code, using the provider chosen in **Help → AI Options…**. Choose whether to share the script/output and a workbook, and check for person identifiers before sending.
- Choose **Analysis → Regression and Correlation → Propensity Scores and Regression** to compare two groups of an observational study by propensity score weighting or 1:1 matching, step by step in a tab of its own, and **Graphics → Graphical Model Designer** to draw a causal diagram and review adjustment sets. A diagram that you add to a report opens there again with a double-click.
- Open **Analysis → Calculator** for the StatsDirect expression calculator. It docks below your work or pops out, with wrapping input and saved calculations for the current session.
- Use **Help → Learning** for biostatistics, epidemiology, practice questions and a tutor connected to your open work. Choose **Use my AI…** to connect. ChatGPT uses its own connection component and account allowance. Microsoft Copilot (work or school) works only where your organisation has set it up; where it has not, choosing it shows how to ask your IT team. Choose **Claude (API key)** for guided setup with an Anthropic workspace developer key. Choose **Google Gemini** to use a Google account through Google's Antigravity CLI, which StatsDirect installs for you after you choose Continue with Google. See [AI providers on managed Macs](Docs/AI-ADMINISTRATION.md) for deployment and sharing controls.

## Build

Requires an Apple Silicon Mac, Xcode command line tools, Python 3, Node.js 26 with pnpm, native Apple Silicon R (for the console headers), and either the .NET 10 SDK or Docker Desktop.

```sh
git clone --recurse-submodules https://github.com/iain-buchan/statsdirect-mac.git
cd statsdirect-mac
npm install --global corepack   # Node 25 and later no longer include it
corepack enable
for dir in Grid Report Learn; do (cd "$dir" && pnpm install --frozen-lockfile); done
./build.sh
```

For Docker, run `./docker-build.sh` instead. The build restores missing submodules at their pinned revision. It resolves the latest published help/tutor snapshot from `statisticalhelp` once and incorporates that pinned content into the app. Installed apps use their bundled content. Use `STATSDIRECT_CONTENT_MODE=offline ./build.sh` to rebuild committed inputs without fetching content; [content build modes](Docs/help-editor-content.md) also cover explicit pins. R is only needed by users when starting an R session.

`./build.sh` defaults to an optimised Release build of the Swift shell and native bridges, retaining runtime safety checks. Matching crash-debugging symbols are saved under `.build/symbols/Release`, outside the app. Use `STATSDIRECT_CONFIGURATION=Debug ./build.sh` for an unoptimised native build; the managed calculation engine uses its existing Release configuration.

Set `STATSDIRECT_APP_OUTPUT="$PWD/.build/ready/StatsDirect.app"` to build separately while an existing copy is running.

Run `./test.sh` for engine and R comparison tests (requires R; `RSCRIPT` can select its executable). The app uses the newest R it finds (CRAN's framework versions, then Homebrew); the script pane runs any R, and the interactive console needs an Apple Silicon R 4.2 or later.

A release is signed and notarised from a tested build by the steps in [SIGNING.md](SIGNING.md), with `Scripts/sign-app.sh` and the entitlements in `StatsDirect.entitlements`.

Help and tutor publications are independent of the engine pin. Their receipts, complete file hashes and shared revision are validated before each app build; [the content contract](Docs/help-editor-content.md) describes explicit refresh and offline verification.

Every push to `main` and every pull request runs `.github/workflows/ci.yml` on a GitHub-hosted Apple Silicon runner: the build, `test.sh`, the JavaScript tests, the Excel and data-file tests, the report export and the WebKit integration driver, and a check that the committed `Content` bundles match their sources.

## Documentation

[Reports](Report/README.md) · [Data grid](Grid/README.md) · [Learning](Learn/README.md) · [Engine and updates](FullEngine/README.md) · [Verification and limitations](Tests/verification.md)
