# Signed Mac app walkthrough for AI and R

Record the release commit, ZIP and executable SHA-256, macOS version, R version, account connection status and date. Open the verified app from the unpacked ZIP in an isolated test profile. Use only the bundled public Example workbook and disposable reports and scripts. Keep other workbooks closed. Never put a sign-in token or private document in the evidence.

Record each step as passed, failed or untested. Save screenshots of the closed and open sections in each pane, the ranges shown by Data used and the actual R output. Record the first result and any retries separately. A mock run does not demonstrate a live ChatGPT reply.

## Worksheet AI Assist

1. Open Help → Example workbook → Parametric. Check the sharing indicator. Choose Help me choose a method → I'm not sure. Describe a before and after measurement on the same people. Check that the investigation list does not return. Try I'm not sure at the measurement scale question too.
2. Start a new conversation with workbook sharing off. Ask for R code for a paired t test of PEFR Before and PEFR After. Check that no workbook data is sent. If the reply needs the data, it should explain how to share them without referring to code that is absent.
3. Share the example and clear the selection. Ask for the same code. Check that a short read to find headings cannot silently supply the analysis. The full data are A2:B10. Expand **Suggested R code**, check Copy, choose Open in R, inspect the fixed input vectors and run the reviewed code. Expect nine complete pairs, Before minus After, mean 56.111111 and two-sided P about 0.001156. Repeat with A:B selected.
4. Select A2:B6 and explicitly ask to use only the selection. Expect a visible note about the five rows while the code is folded. Open in R should go straight to review. Check the scope comment in the script, five pairs, mean 62.6 and two-sided P about 0.019216.
5. Clear the selection. Ask for a script using a snapshot of just A2:B6. If the assistant uses a worksheet binding for those rows, check that the notice names A2:B6 and the available rows 2 to 10. Open in R must offer Cancel by default. Check that cancelling leaves the worksheet in front, then accept the subset and verify that it opens for review without running. Record whether the reply used a binding or literal values. A reply using only literal values after a partial read should still show the scope notice.

## Script AI and Report AI

1. Run a paired t test of A:B locally. In Report AI ask for two short, separately fenced base R examples using only public data. The explanation should precede one closed **Suggested R code** section. Expand it. Check Copy on each block, Copy all R code and Open all in R. Check the order and the text in the editor. Opening code must not execute it. Check the single-block case too.
2. In an interactive R session set a disposable variable. In Script AI ask for two separate R blocks that print distinct values. Check one closed section, with no duplicate buttons below it. Check that Copy matches the chosen block and Run this block runs just that block. Run all blocks must run the two in order, once, in the current session. Check the editor and variable are preserved. A single block should offer Run in this R session.
3. Stop a longer answer after its first complete R block and before the second is complete. In a worksheet or report check Copy and Open in R on the completed block. In the interactive Script pane check Copy and that running the stopped suggestion is disabled. An unfinished block must never be actionable.
4. Check that expanding, collapsing and scrolling leave the controls usable at the narrowest dock width. Close the disposable documents and restore the original app state.
