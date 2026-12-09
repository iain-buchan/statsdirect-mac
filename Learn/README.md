# StatsDirect Learning (macOS)

Open **Help → Learning** or **Help → Learning Options**. This is an integrated closable Mac document: original Windows artwork, 37 lessons, five learner pathways, 108 practice questions, local persistence, real StatsDirect analysis forms and 37 runnable base-R examples with plots. Epidemiology and causal inference are shared foundations. Learning Options has two sections: experience/goals and training provider. The study context and R stage are its first fields, and a learner can practise every built-in question without changing the study context. Statistical skills (beginner/intermediate/advanced), R confidence, exams/courses and learning goals are prominent. Prior-knowledge, date, priority and teaching-style preferences remain in an expandable section. Assessment type is none, continued professional development credits, or AI supported self-assessment; this preference guides the tutor, while practice and portfolio tools remain available.

## Use my ChatGPT

Choose **Use my ChatGPT**. On first use, StatsDirect downloads and installs its connection component (about 127 MB) with progress, cancellation and retry. Then complete sign-in in your browser, return to Learning and press **Send**. Opening Learning or the script AI dock alone never downloads anything; offline lessons remain available. No API key, separate Codex installation or StatsDirect hosting account is needed. The connected account and sign-out are available through **Tutor connection**. Signing out leaves the local portfolio and other apps' accounts unchanged. A pending sign-in can be reopened or cancelled without losing the draft question.

StatsDirect downloads OpenAI's official **Codex App Server 0.175.0** for Apple silicon and uses its managed ChatGPT browser authentication. Access depends on the learner's ChatGPT plan, Codex entitlement, workspace policy and available usage allowance. This does not import existing ChatGPT chats, create a ChatGPT website conversation, or turn a ChatGPT subscription into an API key. See the official [app-server authentication protocol](https://learn.chatgpt.com/docs/app-server) and [authentication guidance](https://learn.chatgpt.com/docs/auth).

Each Send shares bounded recent conversation (up to 40 messages / 60,000 characters), bundled lesson context, learning options and relevant course excerpts with OpenAI. Review identity fields are not automatically attached. Application context is controlled by the selector described below. The learner's ChatGPT/Codex account data controls apply; API `store:false` settings from the separate managed-service prototype do not apply to this connection. Replies are escaped text/code and generated code is never automatically executed.

The native process owns login and token refresh. Credentials are kept by the runtime in macOS Keychain, under a separate StatsDirect runtime home; neither tokens nor login URLs enter the web view or portfolio. Account configuration stays in `~/Library/Application Support/<bundle-id>/ChatGPT Tutor/`. Installed executables use a separate `TutorRuntime/<version>-<hash>/` folder alongside it. No administrator password is needed, and updates or repairs leave existing credentials in place. It does not reuse `~/.codex`, personal API keys or project configuration. Each reply uses an ephemeral thread with **no selected computer environment**, no connected apps/plugins, shell, browser or image tools; approval requests are rejected. Only the seven registered StatsDirect host tools are available; these cannot access arbitrary files, execute R/shell commands or send email. Learning conversation history is managed by the existing local portfolio. The runtime's default available model is used, rather than hardcoding an entitlement-dependent model name.

The runtime is pinned because its app-server interface contains experimental fields, including disabling environment access and dynamic host tools. `Content/Tutor/runtime.json` pins the official release URL, archive SHA-256, every extracted file and OpenAI signing identity. The native installer verifies these before atomic installation and checks files and publisher again before starting the process. Its private staging folder and cross-process lock protect against interrupted or simultaneous installations. Apache licence and notice files ship with StatsDirect and are copied into the installation. Re-signing the connection executable would change its Keychain identity. Contract tests exercise the exact pinned binary. A runtime upgrade must repeat those tests. This remains an unsigned-for-distribution Mac prototype; release signing/notarisation is still outstanding.

Native tests cover browser authentication setup/cancel with the real signed-out runtime, and completed login, answers, usage errors, cancellation/retry and logout with a local protocol fixture. A live model response requires the learner to finish browser sign-in. The optional [managed service prototype](../TutorService/README.md) remains in the repository for future institutional use; it is not the shipped tutor connection.

## Working with open data and results

Learning starts in **Lessons only**, with document sharing off. The compact **Tutor context** strip can select one document or all open documents. Each question using document context requires native confirmation that the listed documents have been checked for person identifiers, before any document names, headings or values are sent. The confirmation is saved in the learning record and exports. Likely identifier headings are withheld and those columns cannot be read. Earlier shared content may remain in the conversation. Context/status updates preserve the draft text. See [sharing controls and institutional policy](../Docs/Learn/TutorPrivacy.md) for limits and the managed setting that disables the online tutor while keeping local learning available.

The host tools list the workspace, read exact worksheet ranges, read open forms/reports/help/R scripts and output, retrieve bundled method help, calculate a supported method, or open another normal analysis form. The native host supplies data from the live grid, rather than asking the model to transcribe or reconstruct it. Dataset IDs refer to a per-question snapshot; edited/closed worksheets are rejected before calculation. New documents opened during a question are not silently added to that question's scope. The embedded grids in analysis forms are readable too.

Direct calculations currently support paired and unpaired t tests, univariate and quick summaries, chi-square 2×2, Fisher's exact test, Wilcoxon signed ranks, Spearman correlation, agreement and normality. The engine supplies defaults and validates inputs; chi-square study design must be specified instead of guessed. Other methods open their ordinary forms for further input. Results go into the existing active report, with engine-generated SVG and the existing R link. A repeated calculation request for the same dataset/method within a question reuses its report entry.

Reads are limited to 4,000 cells across at most 32 columns and 50,000 characters, with no silent sampling or truncation. Missing-cell positions and selected column order are retained. Stale formula caches and Excel errors cannot be calculated. Large documents/R output are explicitly bounded excerpts. Replies show the sources actually used, which are also included in the learning record. The teacher is instructed to inspect available data before asking the learner to paste it, and to distinguish open workbooks from each lesson's fictional example.

## Teaching and records

Study-guide questions carry their lesson title. Prompts from another lesson are collapsed as earlier study guides in the shared conversation, while the current lesson has its own prompt. Older saved prompts are identified by exact bundled text, retaining their original wording and the complete review record. The paired lesson explicitly contrasts repeated/matched observations with different unmatched patients in two periods. The same lesson labels accompany conversation history sent to the tutor.


Supported practice gives feedback after each answer, recording hints and in-app assistance. Independent practice disables in-app tutoring and withholds keys/results until completion or early termination. First answers, reasoning, confidence, question snapshots and provisional scores are saved, together with the complete teaching conversation, activity log and reflection. Existing sessions freeze their question version when created. This is unsupervised practice, not a secure examination. Fixed answer keys score MCQs; free-text reasoning and AI explanations are not independently marked.

**My learning record** previews the record, exports TXT or JSON, and opens a native Mail draft with both formats attached, addressed to the learner's chosen assessment recipient (including a course provider). Sending is completed in Mail. If no Mail sharing service is available, Finder reveals the attachment for manual email. The app cannot verify dispatch, delivery, independent review or CPD accreditation. No email is sent during automated verification.

Records and course packs are stored in `~/Library/Application Support/<bundle-id>/Learning/` with private file permissions. A malformed existing record is not overwritten. Browser preview uses separate browser-local storage and does not sign in or connect to ChatGPT. Test builds use a separate bundle ID and storage.

## Course packs and sources

See [the tutor pack guide](../Docs/Learn/CoursePack/README.md), working provider-course example and returned-assessment template. Learning Options groups the course, assessment email/type and course pack under Your training provider. Provider/version and assessment conditions remain in expandable details. New records use support@statisticalhelp.org; existing custom/provider recipients and historical submissions are preserved. The web reading list is removed from the learner interface. Bundled content is curated between releases; old web caches are retained locally but excluded from new tutor requests. A course URL identifies the course and is not automatically fetched. Provider packs add ordered lessons, numeric examples, R scripts opened without execution and original MCQs. Practical submissions, question versions, attached report/R text snapshots and provider-supplied responses are retained in the record. Returned files are matched by portfolio ID and labelled unauthenticated. Import searchable PDF, UTF-8 Markdown/text or JSON. Retrieval uses local keyword ranking, so relevance and source coverage need review; this is not model fine-tuning. See [the examination-source notes](../Docs/Learn/EXAM-SOURCES.md) for precise access limits and the original-question policy.

## Build and check

The generated `Content/Learn/app.js` is committed, like the existing grid assets. After moving the Learning pin or editing a host-side file (`bank.mjs`, `ai-conversation.mjs`), run `node Learn/build.mjs` with the Grid esbuild dependency installed. Then run:

```
STATSDIRECT_CONTENT_ROOT="$PWD/Content" STATSDIRECT_LEARN_ARCHIVE="$PWD/Docs/Learn/bank.mjs" node --import ./Learn/test-register.mjs --test Learn/Upstream/Learning/*.test.mjs Learn/*.test.mjs Grid/tutor-data.test.mjs
swiftc Sources/LearningLibrary.swift Tests/learning-library-test.swift -o .build/learning-library-test
.build/learning-library-test Content/Learn/lessons.json Content/analysis-menu.json
Scripts/test-tutor-runtime.sh
Scripts/test-tutor-protocol.sh
Scripts/test-tutor-setup.sh
# Optional real GitHub download and publisher check in an isolated test cache:
Scripts/test-tutor-runtime.sh --real-root "$PWD/.build/first-use-real-runtime"
# Pass the REAL_RUNTIME path printed above to the signed-out protocol probe:
python3 Tests/probe-chatgpt-runtime.py .build/first-use-real-runtime/0.175.0-99455054ddeb/bin/codex-app-server Content/Tutor
swiftc Sources/LearningCore.swift Sources/CoursePack.swift Tests/learning-client-test.swift -o .build/learning-client-test
.build/learning-client-test
python3 Tests/test_learning_examples.py
swiftc Sources/TutorRuntime.swift Sources/TutorRuntimeInstaller.swift Sources/ChatGPTTutor.swift Sources/TutorTools.swift Sources/RScriptGenerator.swift Tests/tutor-engine-driver.swift -o .build/tutor-engine-test
.build/tutor-engine-test "$PWD"
Scripts/test-learning-workspace.sh
./build.sh
```

The build creates `StatsDirect.app` with its original calculation engine unchanged. The icon script extracts no new art; it packages the Windows symbol for macOS.

## Teaching content maintenance

`lessons.json` in this directory and `Content/Learn/lessons.json` are managed copies of the Help Editor publication imported by `Scripts/prepare-content-build.py` (see `Docs/help-editor-content.md`); `create-lessons.py` is the retired generator. After a content import, rebuild with `node Learn/build.mjs`. Preserve old challenge text in `previousChallenges` so saved conversations retain their original topic. Increment changed question versions and the bank version; saved attempts retain their original wording and marking. The archived concept imports its original twelve questions from the maintained bank.

The [26 September 2026 content audit](../Docs/Learn/CONTENT-AUDIT-2026-09-26.md) records the scope, corrections, independent numerical checks and sources. It is an AI-assisted audit, not external expert approval.

The [12 October refinements](../Docs/Learn/CONTENT-REFINEMENTS-2026-10-12.md) explicitly select Miettinen–Nurminen risk-difference limits in R, name the matching diagnostic and mean-interval methods, clarify the borderline NNT example, improve narrative rounding and add optional I² learning. The twelve scripts and 35 questions of that date are covered by those checks; the course has since grown to 37 lessons and 108 questions (15 November 2026).

The [curated-library guide](../Docs/Learn/CURATED-LIBRARY.md) describes the 1 October enrichment: objectives, prerequisites, concepts, misconceptions, worked interpretation, levelled discussion prompts, R progression and editorial references. Five new fixed-key questions live in the lesson JSON and join the existing practice engine. The native host supplies the complete selected enrichment to the tutor, records the lesson version with its reply, and reserves room for open-document context. The learner reading-list controls remain retired.

## Mac beta feedback fixes (0.3.17)

Replies stream into the conversation; Markdown, equations and highlighted R code render locally. R blocks provide Copy and Open in R, where the learner reviews the script and presses Run. Expand conversation hides secondary controls on smaller screens. Each lesson resumes its own conversation and draft.

Learning Options save as edited. Professional context, statistical skill and R experience have separate purposes; current preferences override older conversational assumptions. Course question counts follow the selected question set, and reflection after feedback is stored separately from the first answer. New reports/R sessions become available to attach without reopening Learning.

Learning records export as HTML, PDF, DOCX, JSON or text. Version and bounded protocol-event diagnostics accompany the record; credentials, raw tool arguments and runtime logs are excluded. Provider assessment is optional: StatsDirect does not award accreditation or send results automatically.

The pinned runtime requires `features.code_mode_host = true` to deliver registered application tool calls even though `code_mode = false`. Turning the host off produced “tool host is disabled”; the fix was verified against a live ChatGPT session reading bundled example cells, calculating with the real engine and returning the correct result plus R code. No shell, arbitrary files, connected apps or computer environment are enabled.

`python3 Tests/run_beta_feedback.py` exercises the native UI and exports after a build. Add `--live` to use this Mac's existing StatsDirect ChatGPT sign-in with bundled example data. Other checks use a local protocol fixture.

Routine native tests inject a mock tutor before loading Learning; they never initialise the real Keychain-backed runtime. Only an explicit `--live` check uses the saved StatsDirect sign-in.

## The shared Learning code

The platform-neutral Learning code (the page's modules, its tests, `index.html`, `learn.css`, `host-contract.json` and `HOST-CONTRACT.md`) lives in the statisticalhelp repository's `Learning/` folder and is taken here as the git submodule `Learn/Upstream`, pinned by commit in `Learn/upstream-manifest.json`; the Windows version takes the same package. `Learn/import_upstream.py --verify` runs in every build and checks the pin, every file's hash, the copies of `index.html` and `learn.css` in `Content/Learn` (where the app loads the page), the host-contract number against `Sources/LearningHostContract.swift`, and that `package.json` here pins the package's dependencies. To move the pin, once the statisticalhelp commit and its `learning-vX.Y.Z` tag are pushed: `git submodule update --init Learn/Upstream` if the folder is empty; `git -C Learn/Upstream fetch --tags && git -C Learn/Upstream checkout learning-vX.Y.Z`; when the package's `package.json` or `pnpm-lock.yaml` changed, copy both into `Learn/` and run `pnpm install --frozen-lockfile` there; `python3 Learn/import_upstream.py --write` (which also stages the submodule entry); `node Learn/build.mjs`; then commit the submodule, `Learn/upstream-manifest.json`, the two copies in `Content/Learn`, `Learn/package.json` and `Learn/pnpm-lock.yaml` if they changed, and the rebuilt `Content/Learn/app.js`, `Content/AI/conversation.js` and `Content/Learn/THIRD-PARTY-LICENSES.txt` together. The package's code is edited in statisticalhelp, never here; the Learning pin and the help-content pin (`Content/learning-manifest.json`) are independent and move separately.

Host-side files stay in this folder: `build.mjs` (bundles `Upstream/Learning/app.mjs`, remapping its `../Content/Learn/lessons.json` and `./bank.mjs` imports to this folder, as the Windows build does), `bank.mjs` (the provenance shim), `ai-conversation.mjs` (the report pane's conversation page), `authored-content.test.mjs`, `create-lessons.py`, the tutor content landings `AuthoredTutor/` and `lessons.json`, and `test-register.mjs` with `test-resolver.mjs`, which give the shared tests their `bank.mjs` under node. Run the tests as `test.sh` does: `STATSDIRECT_CONTENT_ROOT="$PWD/Content" STATSDIRECT_LEARN_ARCHIVE="$PWD/Docs/Learn/bank.mjs" node --import ./Learn/test-register.mjs --test Learn/Upstream/Learning/*.test.mjs Learn/*.test.mjs`.
