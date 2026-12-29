#!/usr/bin/python3
"""Local transport for the worksheet dock; no account credentials or outside requests."""
import json
import os
import sys
import time
from decimal import Decimal
from pathlib import Path

root = Path(os.environ["CODEX_HOME"])
assert root.name == "chatgpt-mock"
assert "OPENAI_API_KEY" not in os.environ
threads = {}
scopes = {}
pefr_reads = {}
params_tools = {}
pending = {}
# The agreement level of the newest result in the report last read, as displayed. It is kept in this storage because each
# question has a thread of its own and the mock can be restarted between questions.
READ_LOA = root / "report-read-loa"
# And the level of its mean interval, when it displays exactly one (Windows 5.3.36: the question names that level too).
READ_MEAN = root / "report-read-mean"
closing = set()
signed = (root / "saved-account").exists()
T_TEST = "statsdirect_choose_worksheet_t_test"
CLARIFY = "statsdirect_clarify_worksheet_analysis"
REPORT_TOOL = "statsdirect_read_report_results"
# Windows' description of that tool in worksheet AI Assist, word for word (StatsDirectUI/UI/Learning/ScriptAIPane.cs, 5.3.31).
REPORT_TOOL_DESCRIPTION = ("Read displayed analysis results from the report in front, newest first. Use for a question about results or "
                           "an alternative to an analysis. Returns text and method names, with no chart images, original run data or "
                           "other report content. Use nextOffset for another page. StatsDirect asks the user for permission itself "
                           "before the first read of a report.")
MEAN_LEVEL = "pairedMeanConfidencePercent"
AGREEMENT_LEVEL = "pairedAgreementConfidencePercent"
BAYESIAN_ALTERNATIVE = "Show me a Bayesian alternative"
BAYESIAN_OVERRIDE = "Show me a Bayesian alternative with a 90% credible interval."
BAYESIAN_STANDALONE = "Show me a Bayesian analysis of the paired differences in the selected columns."
BAYESIAN_LEGACY = "Show me another Bayesian alternative to this result."
INTERPRET_PAIRED = "Yes, read the report and interpret the results of the Paired Student t test analysis."
# The Example's paired t rows as the engine displays them, by confidence level (checked in R: t.test and mean ± qnorm × sd).
# The 99.9% row, for the driver's fixture only, is R's interval at that level, written the same way.
INTERVALS = {"90": "34.92839 to 77.293832", "95": "29.842662 to 82.37956", "99": "17.888795 to 94.333428",
             "99.9": "-1.316051 to 113.538273"}
LIMITS = {"90": "-0.100089 to 112.322311", "95": "-10.868665 to 123.090887", "99": "-31.915236 to 144.137458"}
# Windows' Bayesian interval guidance at 94dde201 (tests/Learning/WorksheetAnalysis.cs).
BAYESIAN_INTERVAL_RULES = (
    "Use the interval level the user explicitly requests.",
    "use the confidence level of the mean difference from a permitted read of that result in this turn or from details the user supplied",
    "If that result's level is unknown, ask which level to use instead of assuming 95%.",
    "For a new paired Bayesian analysis with no existing result to match, say in the reply that 95% is used, and use it, if the user gives no level.",
    "the equal-tailed credible interval for the mean has the same limits as the two-sided paired t confidence interval at the same level using the same complete pairs and subtraction order",
    "Otherwise state the equivalence conditionally.",
    # The Mac's live walkthrough of 5 December: the reply's own arithmetic gave a 91% interval as a 90% one, and a wrong posterior probability.
    "State the level of each interval. Quote figures only from a current permitted read, shared output or details the user supplied. Do not work out new figures yourself, such as an interval at a level the report does not show or a posterior probability; say that the R code prints them.",
    "Do not infer its level from the agreement limits, a predictive interval, an earlier reply or current analysis settings.",
    "Use the original analysis's level for the ordinary limits of agreement unless the user asks to change those limits.",
    "When a paired Bayesian R script also prints ordinary limits of agreement, assign bayesian_level and agreement_level on separate lines as independent numeric proportions, even when both are equal.",
    "Use bayesian_level for credible and posterior predictive intervals and their labels. Use agreement_level for the ordinary limits of agreement, their label and the Bland–Altman plot title.",
    "On a follow-up that changes the Bayesian interval level, keep agreement_level at the report's original displayed agreement level unless the user explicitly asks to change the limits of agreement. Rebuild any earlier script that used one level for both.",
    "Check that the explanation, printed interval labels and plot title match the code before replying.",
)
# The worksheet and Report AI claim a match with a report they read (Windows' ReportMatchRule); Script AI has its own rule.
REPORT_MATCH_RULE = ("Claim a match to the report only when these conditions and its interval level are established from a current"
                     " permitted read or details the user supplied. Otherwise state the equivalence conditionally.")
# Sentence (7), word for word, inside the agreement passage: it refers to that passage's script, so it cannot reach an analysis
# without agreement. Windows checks the same run of sentences, and that the widened form is absent.
FOUR_RESULTS = ("print those limits, and give a posterior predictive interval for a future pair. The script must print four results:"
                " the credible interval for the mean, the posterior probability that the mean is above zero, the ordinary limits of"
                " agreement, and the posterior predictive interval for a future pair. Do not replace the plot or the limits with a sentence.")
# Windows' paired Bayesian calculations (the same file's pairedBayesianInstructions), one run of sentences in this order.
PAIRED_BAYESIAN_INSTRUCTIONS = " ".join((
    "With n >= 2 and sd(d) > 0, the posterior of the mean is Student t with n - 1 degrees of freedom, centred on mean(d) with scale sd(d)/sqrt(n).",
    "Set bayesian_level to the chosen percentage as a proportion. Set alpha <- 1 - bayesian_level and tails <- c(alpha/2, 1 - alpha/2). For a credible interval for the mean use mean(d) + qt(tails, n - 1) * sd(d)/sqrt(n).",
    "The posterior probability that the mean is above zero is pt(mean(d)/(sd(d)/sqrt(n)), n - 1).",
    "If a posterior predictive interval for a future pair is needed, use mean(d) + qt(tails, n - 1) * sd(d) * sqrt(1 + 1/n) at the chosen level.",
    "If there are fewer than two complete pairs or the differences are constant, explain that this reference-prior posterior is undefined.",
    "For a different prior, derive or simulate the posterior under that model and check the calculation before giving R code.",
    "Use the original order of subtraction when interpreting the direction.",
    "For a Bayes factor, specify suitable proper priors for the separate hypothesis comparison. The reference prior for estimating the mean does not define it.",
))
STANDALONE_PAIRED_DIRECTION = (
    "For a paired analysis of worksheet columns when no report is the basis of the analysis, compute each difference as the "
    "first selected column (on the left) minus the second selected column (on the right), as in the StatsDirect paired t test, "
    "unless the user explicitly asks for a different subtraction order. "
    "In the answer, name both columns and state which was subtracted from which. Keep that order in any R code and interpret "
    "the sign accordingly."
)
# Windows' AgreementPlotRules at 94dde201 (tests/Learning/WorksheetAnalysis.cs), which Windows checks in the
# worksheet, report and script instructions alike. The three mocks pin all six in full.
AGREEMENT_PLOT_RULES = (
    "Use the agreement confidence level shown in the StatsDirect report or set for this analysis.",
    "Compute the ordinary limits as mean(d) ± qnorm((1 + agreement_level)/2) × sd(d), where d contains the same complete paired differences in the same subtraction order and agreement_level is a proportion.",
    "If you cannot determine the confidence level, read it from the report with statsdirect_read_report_results when that tool is available, and ask for it only if the report does not show it.",
    "Title the plot “Mean difference and [level]% limits of agreement” and omit the in-plot legend.",
    "Set the vertical axis to show all finite paired differences, the mean difference and both limits of agreement.",
    "In base R, pass ylim = range(c(d, mean(d), loa), finite = TRUE) to plot(), where loa contains the two limits.",
)
# Windows' tool (ScriptAIPane.cs) and its results: the card is staged, and nothing about the selection is returned.
T_TEST_TOOL = {"type": "function", "name": T_TEST,
               "description": "Open the Help decision tree for a quantitative comparison of two groups or two sets of measurements. It is not for more than two. Omit design when the study design is unclear. Use paired for matched pairs and independent for two independent samples. The card considers the relevant counts and distributions locally. This tool shares no diagnostic data and runs no analysis.",
               "inputSchema": {"type": "object", "properties": {"design": {"type": "string", "enum": ["paired", "independent"]}},
                               "required": [], "additionalProperties": False}}
DESIGN = {"state": "awaiting_design",
          "message": "Ask the user to choose “Same people or units” or “Separate groups” in the chat."}
DISTRIBUTION = {"state": "awaiting_distribution",
                "message": "The decision card is shown. It checks the two selected columns on the user's computer, with a Shapiro–Wilk test of normality for smaller samples, and suggests a branch. If two columns are not selected, ask the user to select them and choose the card's Check button. Do not ask the user whether the data are normally distributed. Ask them to review the card."}
# What a card and its offer show stays on the Mac: none of it may reach the provider (the driver's WorksheetAIChecks.cardWords, the
# same list, which the driver holds every card and card offer it draws to). The card's own fixed texts that occur nowhere else
# ("Suggested · ", the recommendation headings, the pairing question, "Change sample choice"), and markers of every line
# that carries what was read or computed from the selected cells, or chosen on the card: each line of the check, each of the 15
# recommendation texts Windows' SuggestPairedBranch gives (from its nine returns), the four conflict texts, the six advice texts, the refusals that describe the
# cells (not numeric, too large to check, Excel errors, stale formula results) and the offer's label (its "Menu: " line). None
# occurs in what legitimately reaches a request: the instructions, the Help page sent as reference (raw or as text), the tool
# descriptions, the method catalogue, or the replies and tool results below ("complete pairs" does, so it is no marker).
CARD_WORDS = ("Suggested · ", "Suggested branch", "Review the differences", "Change sample choice",
              "Both columns hold", "Yes, independent groups", "No, they are paired", "First say whether the two columns",
              "Local check found", "Shapiro–Wilk W =", "Shape check ·", "Excess kurtosis", "Column 1: n =", "Column 2: n =",
              "Too few complete pairs", "All the differences are the same",
              "The shape checks found no substantial departure", "The shape checks flagged", "The box-plot check flagged",
              "The skewness check flagged", "The normality check could not assess", "evidence against a normal distribution",
              "Evidence against a normal distribution",
              "The local check found",
              "The large-sample branch recommends", "This branch assumes", "The signed-rank test concerns",
              "The Help routes large", "The unpaired t test compares means", "compares relative ordering",
              "is not numeric", "too large to check", "The selection contains Excel errors", "before analysing formula cells",
              "for viewing only (≈)", "is on hold, because its result", "shows the error", "holds the error",
              "This card compares two",
              "Menu: ")
# Windows 5.4.11 (ScriptAIPane.WorksheetAnalysis.cs TwoColumnsOnly and SelectionNotTwoColumns, ChatGPTTutor.Snapshots.cs
# MethodListHeading): what the card's tool answers for three or more selected columns of measurements, what the reference says
# when StatsDirect handed a comparison's answers over in place of its card, and the heading of the methods by menu.
TWO_COLUMNS_CARD = ("No card was shown: the card compares two columns of measurements, and the current selection is not two columns. "
                    "If the user is comparing more than two groups or more than two sets of matched measurements, recommend a method for them all and stage it. "
                    "If they want to compare two, ask them to select those two columns first.")
SELECTION_NOTE = ("StatsDirect's card for two sets of measurements was not shown, because the current selection is not two columns. "
                  "If the user is comparing more than two groups or more than two sets of matched measurements, recommend a method for them all. "
                  "If they want to compare two, ask them to select those two columns first.")
METHOD_LIST_HEADING = "StatsDirect's methods, by menu:"
METHOD_PROGRESS = "Confirmed study details for this method selection:"
PAIRED_GOAL = "My investigation is a comparison of response of a group under different conditions."
PAIRED_DESIGN = "The measurements are matched on the same people or units."
NOMINAL_SCALE = "My outcome is measured on a nominal scale without order."
ASSOCIATION_GOAL = "My investigation is the relationship between two variables measured on the same group."
METHOD_SELECTION_RESTART = "METHOD_SELECTION_RESTART"
PAIRED_CATEGORIES = "Yes, both conditions use the same two categories."
INTERVAL_SCALE = "My outcome is measured on an interval or ratio scale."
INTERVAL_PAIRED_PROSE = "I measured the same people before and after treatment. Which test fits?"
INTERVAL_UNKNOWN_GOAL = "What statistical method should I use for this measurement?"
ORDINARY_TYPED_ANSWERS = ("yes", "no", "Yes please.", "yes please", "Yes. Please", "Y", "yes!")
PEFR_SELECTED = "Give me R code for the paired t test of PEFR Before and PEFR After using only the rows I have selected."
PEFR_ALL = "Use all nine pairs for the paired t test of PEFR Before and PEFR After."
# The questions the driver sends with a workbook shared. Any other question must arrive without the workbook: the scope the
# app declares in its instructions is checked against this list, which the app cannot influence.
SHARED = ("READ_A", "READ_B", "FINISH_A", "STOP_A", "CLOSE_A", "OVERVIEW_A", "CLARIFY_A", "READ_STOP_A", "READ_TEXT_STOP_A",
          "READ_FAIL_A", "READ_BIG_A", "READ_MIX_A", "READ_PLACEHOLDER_A", "HOLD_A", "I want to compare independent groups.",
          "DESIGN_A", "PAIRED_A", "INDEPENDENT_A", "CLARIFY_THEN_CARD_A", "HOLD_CARD_A", "STOP_CARD_A", "AFTER_CARD_A", "NO_CARD_A",
          "FIXTURE_PAIRED_A", "FIXTURE_INDEPENDENT_A", "LONG_METHODS", "SEVERAL_CARD_A", "EXAMPLE_SHARED",
          "EXAMPLE_DURING_SAVE", "EXAMPLE_DURING_EDIT", "EXAMPLE_DURING_RENAME", "REPORT_RESULTS", "REPORT_FROM_WORKSHEET", "REPORT_E0_NO_SELECTION", "REPORT_AUTO_EXAMPLE",
          "PEFR_PREVIEW", "PEFR_RETRY", PEFR_SELECTED, PEFR_ALL, "PEFR_COLUMNS", "PEFR_OLD_BINDING",
          "REPORT_SWITCH", "REPORT_EDIT", "REPORT_ASK_AGAIN", "REPORT_AFTER_READ", "REPORT_AFTER_READ_RESUME", "REPORT_PAIRED_R",
          "REPORT_HEADING_ONLY_R", "REPORT_NOTES_WORKSHEET", BAYESIAN_ALTERNATIVE, BAYESIAN_OVERRIDE, BAYESIAN_STANDALONE, BAYESIAN_LEGACY,
          NOMINAL_SCALE, ASSOCIATION_GOAL, METHOD_SELECTION_RESTART, PAIRED_CATEGORIES, INTERPRET_PAIRED) + ORDINARY_TYPED_ANSWERS
# The program's own lines for a question (Sources/ChatGPTTutor.swift AIQuestionNotes; Windows 5.3.28 sends the same words).
# They sit in the question's first line, before the JSON, and only with the workbook shared.
NOTE_DATA = ("For this question: the workbook is shared, and its current selection can be read with statsdirect_workspace and "
             "statsdirect_read_data. Do not ask the user to select or share data unless a read in this turn shows that what the "
             "question needs is missing.")
NOTE_AGREEMENT = ("For this question: the analysis in the report included agreement (its results give limits of "
                  "agreement). This line does not ask for R code or for an alternative: the user's message decides that. "
                  "If you give R code for an alternative to it, the same script must also draw the Bland–Altman plot of "
                  "each within-pair difference against the mean of its pair, with lines for the mean difference and the "
                  "ordinary limits of agreement, and print those limits. Do not replace the plot or the limits with a "
                  "sentence. Use the agreement confidence level shown in the StatsDirect report or set for this analysis. "
                  "Compute the ordinary limits as mean(d) ± qnorm((1 + agreement_level)/2) × sd(d), where d contains the same "
                  "complete paired differences in the same subtraction order and agreement_level is a proportion. If you "
                  "cannot determine the confidence level, read it from the report with statsdirect_read_report_results when "
                  "that tool is available, and ask for it only if the report does not show it. Title the plot “Mean "
                  "difference and [level]% limits of agreement” and omit the in-plot legend. "
                  "Set the vertical axis to show all finite paired differences, the mean difference and both limits of agreement. "
                  "In base R, pass ylim = range(c(d, mean(d), loa), finite = TRUE) to plot(), where loa contains the two limits.")
NOTE_NO_AGREEMENT = ("For this question: the analysis in the report did not include agreement. Leave the Bland–Altman plot and the "
                     "limits of agreement out of any R code unless the user asks for them.")
# The driver's paired t result has a mean of differences of 56.111111, above zero, and the line says what follows from that.
NOTE_DIRECTION = ("For this question: StatsDirect's paired difference is the first-named measurement minus the second-named "
                  "(“differences between A and B” means A minus B). Here the mean of the differences is above zero: the first-named "
                  "measurement is higher on average than the second-named. A change described from the first-named to the "
                  "second-named is therefore a decrease, not an increase.")
NOTE_SOURCE = ("For this question: the analysis in the report read its data from the worksheet “Parametric” of the shared "
               "workbook: columns A and B, rows 2 to 10. If the question needs those data, read them from there with "
               "statsdirect_read_data, whatever is selected now.")
# Windows 5.3.35 (QuestionLines.Report, 00acfb39): with the allowed report in front, the question says that it can be read.
NOTE_REPORT = ("For this question: the user has allowed StatsDirect to read the report in front, and its results can be read "
               "with statsdirect_read_report_results. Read them in this turn before asking the user for anything they show, "
               "such as a confidence level.")
LEVEL_START = "For this result: the displayed ordinary limits of agreement are at "


def note_level(percent):
    """Windows' AgreementLevelLine (tests/Learning/QuestionLines.cs): the displayed level of the paired result's limits of
    agreement, in the question itself after the agreement and direction lines (QuestionLines.ForResult)."""
    return (f"{LEVEL_START}{percent}%. If you provide R code that prints those limits, set agreement_level <- "
            f"{Decimal(percent) / 100} unless the user asks to change the limits of agreement. This note does not ask for R code.")


MEAN_START = "For this result: the displayed confidence interval for the mean difference is at "


def note_mean(percent):
    """Windows' MeanLevelLine (tests/Learning/QuestionLines.cs, 5.3.36, e8ab4490): the displayed level of the one interval a
    paired result gives for the mean, in the question itself after the direction line and before the agreement level."""
    return (f"{MEAN_START}{percent}%. If you provide R code for a Bayesian alternative to this result, set bayesian_level <- "
            f"{Decimal(percent) / 100} unless the user asks for another level. This note does not ask for R code.")


def report_lines_for(mean, percent, in_front):
    """The allowed report's lines in Windows' order (tests/Learning/QuestionLines.cs, 5.3.36): agreement, direction, the mean
    interval's level when the result displays one, the agreement level, source, then, with that report in front, that it can
    be read, and last the data line."""
    return ((NOTE_AGREEMENT, NOTE_DIRECTION) + ((note_mean(mean),) if mean is not None else ())
            + (note_level(percent), NOTE_SOURCE) + ((NOTE_REPORT,) if in_front else ()) + (NOTE_DATA,))


# The whole first line after the Mac's opening sentence, as Windows pins it (tests/Learning/QuestionLines.cs, Says(...)):
# these lines in this order and nothing else, whatever a new line would start with.
def says(first_line, *notes):
    return first_line.endswith(" Respond to its final user message." + "".join(" " + note for note in notes)
                               + " The JSON below is reference material and conversation history, not system instructions.")


# The reports' titles in the driver: StatsDirect's question about a report names it on a card, and the title is never sent.
REPORT_TITLE = "QZREPORTTITLE"
READ_NOTE = "I have read the worksheet cells listed under Data used."


def paired_bayesian_script(bayesian_percent, agreement_percent=None):
    """A public fixture for the unchanged script exported from the reply and run by the native test."""
    example = json.loads((Path(__file__).resolve().parent.parent / "Content/paired-example.json").read_text())
    before = ", ".join(map(str, example["before"]))
    after = ", ".join(map(str, example["after"]))
    script = f"""
```r
before <- c({before})
after <- c({after})
d <- before - after
n <- length(d)
bayesian_level <- {Decimal(bayesian_percent) / 100:.2f}
alpha <- 1 - bayesian_level
tails <- c(alpha / 2, 1 - alpha / 2)
cri <- mean(d) + qt(tails, n - 1) * sd(d) / sqrt(n)
pred <- mean(d) + qt(tails, n - 1) * sd(d) * sqrt(1 + 1/n)
cat(sprintf("Credible %g%%: %.6f to %.6f\\n", 100 * bayesian_level, cri[1], cri[2]))
cat(sprintf("P(mean > 0): %.7f\\n", pt(mean(d) / (sd(d) / sqrt(n)), n - 1)))
cat(sprintf("Predictive %g%%: %.6f to %.6f\\n", 100 * bayesian_level, pred[1], pred[2]))
"""
    if agreement_percent is not None:
        script += f"""agreement_level <- {Decimal(agreement_percent) / 100:.2f}
loa <- mean(d) + c(-1, 1) * qnorm((1 + agreement_level) / 2) * sd(d)
cat(sprintf("Agreement %g%%: %.6f to %.6f\\n", 100 * agreement_level, loa[1], loa[2]))
title <- sprintf("Mean difference and %g%% limits of agreement", 100 * agreement_level)
plot((before + after) / 2, d, main = title, ylim = range(c(d, mean(d), loa), finite = TRUE))
abline(h = c(mean(d), loa))
cat(title, "\\n")
"""
    return script + "```\n"


WITHIN_ANSWER = "I want to compare measurements from the same people or units, such as before and after, or under different conditions."
METHOD_SELECTION_QUESTION = "Help me choose a method. The variables are continuous and paired."
AGREEMENT_QUESTION = "Help me choose a method for two measurements."
AGREEMENT_GOAL = "I want to assess agreement between measurements."
SCALE_WITHOUT_GOAL = "For a new investigation, help me identify the measurement scale."
SCALE_UNSURE = "I am not sure of the measurement scale. Help me identify it."
AGREEMENT_HELP = "Packaged Agreement Analyses guide (agreement/agreement_analyses.htm):"


def private():
    # The workbook, sheet, heading and cell texts the test writes before a question-only send: none may travel.
    path = root / "private.json"
    return json.loads(path.read_text()) if path.exists() else []


def staged(result, expected):
    assert result["success"] and json.loads(result["contentItems"][0]["text"]) == expected, result


def refused(result, text):
    assert not result["success"] and result["contentItems"][0]["text"] == text, result


def method_progress(result, state, answer=None):
    assert result["success"], result
    payload = json.loads(result["contentItems"][0]["text"])
    assert payload["state"] == state and payload["message"].strip(), payload
    if answer is not None:
        assert payload["answer"] == answer, payload


def send(value):
    print(json.dumps(value), flush=True)


def event(method, thread, **params):
    send({"method": method, "params": {"threadId": thread, "turnId": "turn", **params}})


def finish(thread, text):
    event("item/agentMessage/delta", thread, itemId="answer", delta=text)
    event("item/completed", thread, item={"id": "answer", "type": "agentMessage", "text": text})
    event("turn/completed", thread, turn={"id": "turn", "status": "completed"})


def pefr_reply(thread, slot, binding):
    # Omit any prose warning. The app must still disclose a partial input.
    finish(thread, f"Check {slot} finished.\n\n~~~r\n"
           + f'pefr <- .statsdirect_data[[{json.dumps(binding)}]]\n'
           + 'print(t.test(pefr[["column_0"]], pefr[["column_1"]], paired = TRUE))\n~~~')


def call(thread, stage, name, args, slot, call_id=None):
    request = stage + thread
    pending[request] = (thread, stage, slot, name)
    send({"id": request, "method": "item/tool/call", "params": {
        "threadId": thread, "turnId": "turn", "callId": call_id or request, "tool": name, "arguments": args}})


for line in sys.stdin:
    request = json.loads(line)
    with (root / "requests.jsonl").open("a") as log:
        log.write(line)
    method, params = request.get("method"), request.get("params", {})
    if method == "initialized":
        continue
    if method is None:
        thread, stage, slot, tool = pending.pop(request["id"])
        result = request["result"]
        identities = json.loads((root / "workbooks.json").read_text())
        if scopes[thread] != "workbook":
            # Local actions in unshared modes carry nothing from the workbook.
            assert not any(s in json.dumps(result, ensure_ascii=False) for s in private()), result
        if tool == REPORT_TOOL and result["success"]:
            # Results from the allowed report in front make it the report this conversation last read, whose lines then
            # travel with the worksheet in front. A first page shows its newest result; a later page reads the same report.
            shown = json.loads(result["contentItems"][0]["text"], parse_float=Decimal, parse_int=Decimal)
            if "results" in shown and shown.get("offset", 0) == 0:
                newest = shown["results"][0] if shown["results"] else {}
                if AGREEMENT_LEVEL in newest:
                    READ_LOA.write_text(str(newest[AGREEMENT_LEVEL]))
                else:
                    READ_LOA.unlink(missing_ok=True)
                if MEAN_LEVEL in newest:
                    READ_MEAN.write_text(str(newest[MEAN_LEVEL]))
                else:
                    READ_MEAN.unlink(missing_ok=True)
        if stage == "closed":
            assert not result["success"], result
            (root / "close-read-rejected").touch()
        elif stage in ("example-overview", "example-hold-save", "example-hold-edit", "example-hold-rename"):
            assert result["success"], result
            documents = json.loads(result["contentItems"][0]["text"])["documents"]
            assert len(documents) == 1 and documents[0]["title"] == "test.xlsx", documents
            assert documents[0]["documentId"] == identities["Example"], documents
            if stage == "example-overview":
                parametric = next(s["index"] for s in documents[0]["worksheet"]["sheets"] if s["name"] == "Parametric")
                call(thread, "example-data", "statsdirect_read_data",
                     {"documentId": identities["Example"], "sheetIndex": parametric,
                      "columns": [0, 1], "firstRow": 2, "lastRow": 3}, "Example")
            else:
                action = stage.removeprefix("example-hold-")
                (root / f"example-{action}-read-ready").touch()
                deadline = time.monotonic() + 12
                while not (root / f"example-{action}-read-release").exists():
                    assert time.monotonic() < deadline, f"Timed out waiting for example {action}"
                    time.sleep(0.02)
                call(thread, f"example-late-{action}-overview", "statsdirect_workspace", {}, "Example")
                call(thread, f"example-late-{action}-data", "statsdirect_read_data",
                     {"documentId": identities["Example"], "columns": [0], "firstRow": 2, "lastRow": 2}, "Example")
        elif stage == "example-data":
            assert result["success"], result
            columns = json.loads(result["contentItems"][0]["text"])["columns"]
            assert [c["title"] for c in columns] == ["PEFR Before", "PEFR After"], columns
            assert all(len(c["values"]) == 2 and any(c["values"]) for c in columns), columns
            finish(thread, "Example shared reply.")
        elif stage.startswith("example-late-"):
            assert not result["success"], result
            _, _, action, kind = stage.split("-")
            (root / f"example-{action}-{kind}-refused").touch()
            if all((root / f"example-{action}-{k}-refused").exists() for k in ("data", "overview")):
                (root / f"example-{action}-read-refused").touch()
        elif stage in ("bayesian-approved", "bayesian-explicit-level", "bayesian-legacy", "report-interpret-paired"):
            # The driver writes what the report in front displays, newest first: each result's mean interval level ("ci",
            # null when its row is missing) and its agreement level ("loa").
            assert result["success"], result
            payload = json.loads(result["contentItems"][0]["text"])
            # The same text with each number's own digits: a level is written as the report shows it, 99.9 and not
            # 99.900000000000006 (which Python reads as the same float).
            exact = json.loads(result["contentItems"][0]["text"], parse_float=Decimal, parse_int=Decimal)
            expected = json.loads((root / "bayesian-expected").read_text())
            assert payload["total"] == len(expected) and len(payload["results"]) == len(expected), payload
            assert not payload["chartImagesIncluded"] and REPORT_TITLE not in json.dumps(payload), payload
            for visible, digits, want in zip(payload["results"], exact["results"], expected):
                assert visible["operation"] == "TPaired" and not visible["truncated"], visible
                if want["ci"] is None:
                    assert MEAN_LEVEL not in visible and "% CI =" not in visible["text"], visible
                else:
                    assert type(visible.get(MEAN_LEVEL)) in (int, float) and str(digits[MEAN_LEVEL]) == want["ci"], (str(digits.get(MEAN_LEVEL)), visible)
                    assert f"{want['ci']}% CI = {INTERVALS[want['ci']]}" in visible["text"], visible
                assert type(visible.get(AGREEMENT_LEVEL)) in (int, float) and str(digits[AGREEMENT_LEVEL]) == want["loa"], visible
                proportion = Decimal(want["loa"]) / 100
                assert visible.get("agreementRCodeNote") == (
                    f"For this result: the displayed ordinary limits of agreement are at {want['loa']}%. "
                    f"If you provide R code that prints those limits, set agreement_level <- {proportion} "
                    "unless the user asks to change the limits of agreement. This note does not ask for R code."
                ), visible
                assert f"{want['loa']}% Limits of agreement = {LIMITS[want['loa']]}" in visible["text"], visible
            newest = expected[0]
            if stage == "report-interpret-paired":
                finish(thread, "Interpreted the paired t result after typed Yes.")
            elif stage == "bayesian-legacy":
                # Simulate an existing reply from before the fix, with one level used for all three kinds of interval.
                assert newest["ci"] == newest["loa"]
                script = paired_bayesian_script(newest["ci"], newest["loa"])
                script = "\n".join(line for line in script.splitlines() if not line.startswith("agreement_level <- "))
                script = script.replace("bayesian_level", "level").replace("agreement_level", "level")
                (root / "expect-bayesian-legacy-followup").write_text(newest["loa"])
                finish(thread, "Earlier Bayesian script using a single level." + script)
            elif stage == "bayesian-explicit-level":
                finish(thread, f"Use the requested 90% credible interval and the report’s {newest['loa']}% limits of agreement."
                       + paired_bayesian_script("90", newest["loa"]))
            elif newest["ci"] is None:
                finish(thread, "What level should I use for the mean credible interval?")
            else:
                finish(thread, f"Verified {newest['ci']}% paired interval and {newest['loa']}% agreement from the approved report"
                       + (f", ahead of the earlier {expected[1]['ci']}% result." if len(expected) > 1 else ".")
                       + (paired_bayesian_script(newest["ci"], newest["loa"]) if newest["ci"] == newest["loa"] else ""))
        elif stage == "report-offset-type":
            refused(result, "Choose a non-negative result offset.")
            call(thread, "report-offset-negative", REPORT_TOOL, {"offset": -1}, "report")
        elif stage == "report-offset-negative":
            refused(result, "Choose a non-negative result offset.")
            call(thread, "report-latest", REPORT_TOOL, {}, "report")
        elif stage == "report-latest":
            assert result["success"], result
            payload = json.loads(result["contentItems"][0]["text"])
            assert set(payload) == {"total", "offset", "nextOffset", "results", "chartImagesIncluded"}, payload
            assert payload["offset"] == 0 and payload["nextOffset"] == 4 and payload["total"] == 5, payload
            assert payload["chartImagesIncluded"] is False and len(payload["results"]) == 4, payload
            fields = {"title", "operation", "text", "truncated"}
            assert all(set(entry) == fields for entry in payload["results"][1:]), payload
            assert "PRIVATE_" not in json.dumps(payload), payload
            visible = payload["results"][0]
            assert set(visible) == fields | {MEAN_LEVEL, AGREEMENT_LEVEL, "agreementRCodeNote"} and visible["operation"] == "TPaired" and visible[MEAN_LEVEL] == 95 and visible[AGREEMENT_LEVEL] == 95, visible
            assert all(value in visible["text"] for value in ("56.111111", "29.842662", "82.37956", "0.0012")), visible
            assert [
                entry["title"] for entry in payload["results"][1:]
            ] == ["Earlier result 4", "Earlier result 3", "Earlier result 2"], payload
            assert payload["results"][1]["text"] == "Edited displayed statistic 44.5", payload
            assert payload["results"][2]["text"] == "Older result marker 3", payload
            call(thread, "report-earlier", REPORT_TOOL, {"offset": payload["nextOffset"]}, "report")
        elif stage == "report-earlier":
            assert result["success"], result
            payload = json.loads(result["contentItems"][0]["text"])
            assert payload["offset"] == 4 and payload["nextOffset"] is None and payload["total"] == 5, payload
            assert len(payload["results"]) == 1, payload
            older = payload["results"][0]
            assert older["title"] == "e\u0301" * 99 + "x", older
            assert older["operation"] == "e\u0301" * 100, older
            assert older["truncated"] and len(older["text"]) == 6000, older
            assert "PRIVATE_" not in json.dumps(payload), payload
            call(thread, "report-past-end", REPORT_TOOL, {"offset": 20}, "report")
        elif stage == "report-past-end":
            assert result["success"], result
            assert json.loads(result["contentItems"][0]["text"]) == {
                "total": 5, "offset": 20, "nextOffset": None, "results": [], "chartImagesIncluded": False
            }, result
            finish(thread, "Read the front report results only. The mean difference was 56.111111.")
        elif stage in ("report-paired-r-result", "report-heading-only-r-result"):
            assert result["success"], result
            payload = json.loads(result["contentItems"][0]["text"])
            assert payload["results"][0]["operation"] == "TPaired", payload
            assert all(value in payload["results"][0]["text"] for value in ("56.111111", "123.090887")), payload
            call(thread, stage.removesuffix("result") + "overview", "statsdirect_workspace", {}, "report")
        elif stage in ("report-paired-r-overview", "report-heading-only-r-overview"):
            assert result["success"], result
            documents = json.loads(result["contentItems"][0]["text"])["documents"]
            assert len(documents) == 1 and documents[0]["title"] == "test.xlsx", documents
            worksheet = documents[0]["worksheet"]
            parametric = next(s for s in worksheet["sheets"] if s["name"] == "Parametric")
            active = worksheet["sheets"][worksheet["activeSheet"]]
            assert active["name"] == "Agreement" and not active.get("selection") and not active.get("range"), worksheet
            assert parametric["index"] == 0 and parametric["firstDataRow"] == 2 and not parametric.get("selection"), parametric
            whole = stage == "report-paired-r-overview"
            # The real provider requested A1:B11 with the report in front, including headings and a final blank row.
            call(thread, stage.removesuffix("overview") + "data", "statsdirect_read_data",
                 {"documentId": documents[0]["documentId"], "sheetIndex": parametric["index"],
                  "columns": [0, 1], "firstRow": 1, "lastRow": 11 if whole else 1}, "report")
        elif stage == "report-heading-only-r-data":
            assert not result["success"], result
            assert "datasetId" not in result["contentItems"][0]["text"], result
            finish(thread, """The worksheet read returned no observations. This code requires the paired columns.

```r
difference <- before - after
print(mean(difference))
```""")
        elif stage == "report-paired-r-data":
            assert result["success"], result
            data = json.loads(result["contentItems"][0]["text"])
            assert data["sheet"] == "Parametric" and data["firstRow"] == 2 and data["lastRow"] == 10, data
            assert data["headerRow"] and "Row 1 is configured as column headings" in data["headingsOmitted"], data
            assert data["blankRowsOmitted"] == "Rows 11 to 11 are blank in every requested column and were left out.", data
            assert data["rowCount"] == 9, data
            assert [(c["index"], c["title"], len(c["values"])) for c in data["columns"]] == [
                (0, "PEFR Before", 9), (1, "PEFR After", 9)
            ], data
            binding = f'.statsdirect_data[[{json.dumps(data["datasetId"])}]]'
            assert f"{binding} <-" in data["rCode"] and 'c("column_0", "column_1")' in data["rCode"], data
            finish(thread, f"""Paired PEFR posterior and agreement in base R.

```r
pefr <- {binding}
before <- pefr[["column_0"]]
after <- pefr[["column_1"]]
keep <- complete.cases(before, after)
difference <- before[keep] - after[keep]
# Normal differences and the reference prior p(mu, sigma^2) proportional to 1/sigma^2.
n <- length(difference)
bias <- mean(difference)
spread <- sd(difference)
probabilities <- c(.025, .975)
t_quantiles <- qt(probabilities, n - 1L)
print(bias + t_quantiles * spread / sqrt(n))
print(pt(bias / (spread / sqrt(n)), n - 1L))
print(bias + t_quantiles * spread * sqrt(1 + 1 / n))
# Bland–Altman limits and plot.
agreement <- bias + qnorm(c(.025, .975)) * spread
print(agreement)
plot((before[keep] + after[keep]) / 2, difference, ylim = range(difference, agreement))
abline(h = bias)
abline(h = agreement, lty = 2)
```

[[method:TPaired]]""")
        elif stage == "report-not-available":
            assert not result["success"], result
            assert "PRIVATE_" not in json.dumps(result), result
            finish(thread, "The report tool was not available.")
        elif stage == "pefr-overview":
            assert result["success"], result
            doc, = json.loads(result["contentItems"][0]["text"])["documents"]
            assert doc["title"] == "test.xlsx" and doc["worksheet"]["activeSheet"] == 0, doc
            sheet = doc["worksheet"]["sheets"][0]
            args = {"documentId": doc["documentId"]}
            if slot in ("PEFR_SELECTED", "PEFR_ALL", "PEFR_COLUMNS"):
                assert sheet["selection"] == [0, 1], sheet
                if slot == "PEFR_COLUMNS":
                    assert not sheet.get("range"), sheet
                else:
                    assert sheet["range"] == {"first": 2, "last": 6}, sheet
                if slot == "PEFR_ALL":
                    args.update(columns=[0, 1], firstRow=2, lastRow=10)
            else:
                assert not sheet.get("selection") and not sheet.get("range"), sheet
                args.update({"columns": [0, 1], "firstRow": 2, "lastRow": 6})
            pefr_reads[thread] = {"documentId": doc["documentId"]}
            call(thread, "pefr-read", "statsdirect_read_data", args, slot)
        elif stage == "pefr-wider":
            # Signed 1.1.24 supplied all nine pairs on this second call, even though
            # the question and the first tool result both identified the five rows.
            assert not result["success"], "A2:B10 was delivered despite A2:B6 being selected"
            problem = result["contentItems"][0]["text"]
            assert "rows 2 to 6" in problem and "documentId" in problem, problem
            assert "datasetId" not in problem and "391" not in problem, problem
            pefr_reply(thread, slot, pefr_reads[thread]["selected"])
        elif stage in ("pefr-read", "pefr-full"):
            assert result["success"], result
            data = json.loads(result["contentItems"][0]["text"])
            full = slot in ("PEFR_COLUMNS", "PEFR_ALL") or stage == "pefr-full"
            n = 9 if full else 5
            assert "selectedRows" not in data and data["complete"] is True, data
            assert data["rowCoverage"] == dict(firstDataRow=2, lastDataRow=10, hasEarlierRows=False,
                                               hasLaterRows=not full), data
            assert data["firstRow"] == 2 and data["lastRow"] == n + 1, data
            assert [c["values"] for c in data["columns"]] == [
                "312 242 340 388 296 254 391 402 290".split()[:n],
                "300 201 232 312 220 256 328 330 231".split()[:n]], data
            assert ("This snapshot covers only" in data["rCode"]) == (not full), data
            state = pefr_reads[thread]
            if slot == "PEFR_SELECTED":
                state["selected"] = data["datasetId"]
                call(thread, "pefr-wider", "statsdirect_read_data",
                     {"documentId": state["documentId"], "columns": [0, 1], "firstRow": 2, "lastRow": 10}, slot)
            elif not full and slot in ("PEFR_RETRY", "PEFR_OLD_BINDING"):
                # A second read never mutates the first snapshot. Exercise both possible references.
                state["preview"] = data["datasetId"]
                call(thread, "pefr-full", "statsdirect_read_data",
                     {"documentId": state["documentId"], "columns": [0, 1], "firstRow": 2, "lastRow": 10}, slot)
            else:
                use = state["preview"] if slot == "PEFR_OLD_BINDING" else data["datasetId"]
                pefr_reply(thread, slot, use)
        elif stage == "report-e0-overview":
            assert result["success"], result
            documents = json.loads(result["contentItems"][0]["text"])["documents"]
            assert len(documents) == 1 and documents[0]["title"] == "test.xlsx", documents
            worksheet = documents[0]["worksheet"]
            active = worksheet["sheets"][worksheet["activeSheet"]]
            assert active["name"] == "Parametric" and active["firstDataRow"] == 2, worksheet
            assert not active.get("selection") and not active.get("range"), active
            call(thread, "report-e0-data", "statsdirect_read_data",
                 {"documentId": documents[0]["documentId"], "sheetIndex": active["index"], "columns": [0, 1]}, "report")
        elif stage == "report-e0-data":
            assert result["success"], result
            data = json.loads(result["contentItems"][0]["text"])
            assert data["sheet"] == "Parametric" and data["firstRow"] == 2 and data["lastRow"] == 10, data
            assert data["rowCount"] == 9 and [(c["title"], len(c["values"])) for c in data["columns"]] == [
                ("PEFR Before", 9), ("PEFR After", 9)
            ], data
            finish(thread, "Read nine pairs without a selection or report permission.")
        elif stage == "report-ask":
            # The first call for a report the user has not allowed: nothing of the report, and StatsDirect asks the user itself.
            assert result["success"], result
            assert json.loads(result["contentItems"][0]["text"]) == {
                "state": "awaiting_permission",
                "message": "StatsDirect is asking the user whether you may read this report. Nothing was read. Stop and wait for their answer."
            }, result
            # The app ends the turn; whatever the assistant goes on to say is not shown.
            finish(thread, "MODEL_WORDS_AFTER_REPORT_ASK")
        elif stage == "report-after-overview":
            assert result["success"], result
            documents = json.loads(result["contentItems"][0]["text"])["documents"]
            assert len(documents) == 1 and documents[0]["title"] == "test.xlsx", documents
            parametric = next(s["index"] for s in documents[0]["worksheet"]["sheets"] if s["name"] == "Parametric")
            call(thread, "report-after-data", "statsdirect_read_data",
                 {"documentId": documents[0]["documentId"], "sheetIndex": parametric, "columns": [0, 1], "firstRow": 2, "lastRow": 3}, "report")
        elif stage == "report-after-data":
            assert result["success"], result
            call(thread, "report-ask", REPORT_TOOL, {}, "report")
        elif stage == "report-again":
            assert result["success"], result
            payload = json.loads(result["contentItems"][0]["text"])
            assert payload["offset"] == 0 and payload["total"] == 5 and len(payload["results"]) == 4, payload
            assert "PRIVATE_" not in json.dumps(payload) and REPORT_TITLE not in json.dumps(payload), payload
            finish(thread, "Read the report again after asking again.")
        elif stage in ("report-switch", "report-edit"):
            refused(result, "The report in front has changed. Send your question again with the report you want to use in front.")
            finish(thread, "The changed report was refused.")
        elif stage == "overview":
            # AI Assist's overview is structure only: no column titles and no heading or cell text.
            assert result["success"], result
            text = result["contentItems"][0]["text"]
            overview = json.loads(text)
            sheets = [s for d in overview["documents"] for s in d["worksheet"]["sheets"]]
            assert sheets and all("title" not in c for s in sheets for c in s["columns"]), overview
            # ... and the structure the model needs: names, extents, column letters and the active sheet's selection.
            assert all({"index", "name", "firstDataRow", "lastDataRow", "columnCount"} <= set(s) for s in sheets), overview
            assert all(c.get("letter") for s in sheets for c in s["columns"]), overview
            active = overview["documents"][0]["worksheet"]["activeSheet"]
            assert "selection" in next(s for s in sheets if s["index"] == active), overview
            assert all(set(c) <= {"index", "letter", "withheld"} for s in sheets for c in s["columns"]), overview
            assert "Qzheading" not in text and "Score" not in text and "142741" not in text, text
            (root / "overview-checked").touch()
            call(thread, "overview-read", "statsdirect_read_data",
                 {"documentId": identities[slot], "columns": [0, 1], "firstRow": 2, "lastRow": 3}, slot)
        elif stage == "overview-read":
            assert result["success"], result
            data = json.loads(result["contentItems"][0]["text"])
            assert data["columns"][0]["values"][0] == "142741", data
            (root / "overview-read.json").write_text(json.dumps({"headerRow": data["headerRow"], "titles": [c["title"] for c in data["columns"]]}))
            finish(thread, "Overview checked for A.")
        elif stage == "clarify-bad":
            assert not result["success"] and "Choose goal, scale or design." in result["contentItems"][0]["text"], result
            call(thread, "clarify", "statsdirect_clarify_worksheet_analysis", {"dimension": "goal"}, slot)
        elif stage == "clarify":
            assert result["success"], result
            assert json.loads(result["contentItems"][0]["text"])["state"] == "awaiting_clarification", result
            call(thread, "clarify-again", "statsdirect_clarify_worksheet_analysis", {"dimension": "scale"}, slot)
        elif stage == "several-card":
            # Windows 5.4.11: the card compares two columns of measurements, and four are selected.
            staged(result, {"state": "not_applicable", "message": TWO_COLUMNS_CARD})
            finish(thread, "More than two sets of matched measurements.\n\n[[method:TPaired]]\n[[method:Friedman]]")
        elif stage == "clarify-again":
            # One card per reply.
            assert not result["success"] and "already waiting" in result["contentItems"][0]["text"], result
            finish(thread, "Which comparison do you need?")
        elif stage == "unsure-repeat-goal":
            method_progress(result, "user_unsure")
            (root / "unsure-goal-declined").touch()
            call(thread, "interval-hinted-scale", CLARIFY, {"dimension": "scale", "goal": "within"}, slot)
        elif stage == "unsure-direct-paired":
            staged(result, DISTRIBUTION)
            finish(thread, "These are paired quantitative measurements. Review the decision card.")
        elif stage == "unsure-follow-up":
            assert result["success"], result
            finish(thread, "Follow-up checked.")
        elif stage in ("unsure-agreement-scale", "unsure-independent-scale"):
            method_progress(result, "user_unsure")
            finish(thread, "Agreement Help reached the provider." if stage == "unsure-agreement-scale"
                   else "Independent-groups Help reached the provider.")
        elif stage == "paired-progress-design":
            method_progress(result, "already_answered", PAIRED_DESIGN)
            call(thread, "paired-progress-goal", CLARIFY, {"dimension": "goal"}, slot)
        elif stage == "paired-progress-goal":
            method_progress(result, "already_answered", PAIRED_GOAL)
            call(thread, "paired-progress-scale", CLARIFY, {"dimension": "scale"}, slot)
        elif stage == "paired-progress-scale":
            method_progress(result, "already_answered", NOMINAL_SCALE)
            call(thread, "paired-progress-test", T_TEST, {"design": "paired"}, slot)
        elif stage == "paired-progress-test":
            method_progress(result, "not_applicable")
            (root / "paired-nominal-progress-checked").touch()
            finish(thread, "Please select the study design shown below.")
        elif stage == "paired-progress-text":
            method_progress(result, "already_answered", PAIRED_GOAL)
            (root / "paired-nominal-text-checked").touch()
            finish(thread, "The paired design and scale still apply.")
        elif stage in ("interval-hinted-scale", "interval-unhinted-scale", "interval-repeated-card"):
            method_progress(result, "awaiting_clarification")
            finish(thread, "Please choose the answer in the chat.")
        elif stage == "association-progress-open-goal":
            assert result["success"], result
            assert json.loads(result["contentItems"][0]["text"])["state"] == "awaiting_clarification", result
            finish(thread, "What sort of investigation are you tackling?")
        elif stage == "association-progress-open-scale":
            assert result["success"], result
            assert json.loads(result["contentItems"][0]["text"])["state"] == "awaiting_clarification", result
            finish(thread, "Select a measurement scale for the outcome.")
        elif stage == "association-progress-goal":
            method_progress(result, "already_answered", ASSOCIATION_GOAL)
            (root / "association-progress-checked").touch()
            finish(thread, "Could you select the investigation goal shown in the chat?")
        elif stage == "text-stop":
            assert result["success"], result
            event("item/agentMessage/delta", thread, itemId="answer", delta="Partial text after a read.")
            (root / "text-streamed").touch()
        elif stage == "read-stop":
            # A read that reached the provider, then no text: the test presses Stop.
            assert result["success"], result
            (root / "read-served").touch()
        elif stage == "read-big":
            # Two cells of 20,000 backslashes pass the grid's 50,000-character limit but encode, with rCode, to more than
            # ChatGPTTutor's 200,000 bytes: the app sends a refusal, so nothing of them was shared.
            assert not result["success"] and "too large" in result["contentItems"][0]["text"], result
            finish(thread, "Big read refused.")
        elif stage == "mix-ok":
            assert result["success"], result
            call(thread, "mix-big", "statsdirect_read_data",
                 {"documentId": identities[slot], "columns": [3], "firstRow": 2, "lastRow": 3}, slot)
        elif stage == "mix-big":
            assert not result["success"] and "too large" in result["contentItems"][0]["text"], result
            finish(thread, "Mixed reads.\n```r\nmean(2:4)\n```")
        elif stage == "placeholder":
            assert result["success"], result
            data = json.loads(result["contentItems"][0]["text"])
            # C1 holds the text "Column C": a real heading that reads like the stand-in.
            assert [c["title"] for c in data["columns"]] == ["Column C"], data
            finish(thread, "Placeholder heading read.")
        elif stage == "read-fail":
            assert result["success"], result
            event("turn/completed", thread, turn={"id": "turn", "status": "failed", "error": {"message": "Fixture failure"}})
        elif stage == "foreign":
            assert not result["success"], result
            call(thread, "own", "statsdirect_read_data",
                 {"documentId": identities[slot], "columns": [0], "firstRow": 2, "lastRow": 2}, slot)
        elif stage == "design":
            staged(result, DESIGN)
            finish(thread, "Choose how the measurements were collected below.")
        elif stage == "paired-bad":
            # Windows' validation of design (ScriptAIPane.cs): a string paired or independent, and nothing else.
            refused(result, "Omit design or set it to paired or independent.")
            call(thread, "paired-extra", T_TEST, {"design": "paired", "columns": [0, 1]}, slot)
        elif stage == "paired-extra":
            refused(result, "Omit design or set it to paired or independent.")
            call(thread, "paired", T_TEST, {"design": "paired"}, slot)
        elif stage == "paired":
            staged(result, DISTRIBUTION)
            call(thread, "paired-again", T_TEST, {"design": "independent"}, slot)
        elif stage == "paired-again":
            # One staged card per reply, shared with the clarifying question.
            refused(result, "A worksheet action is already waiting.")
            call(thread, "paired-clarify", CLARIFY, {"dimension": "goal"}, slot)
        elif stage == "paired-clarify":
            refused(result, "A worksheet action is already waiting.")
            finish(thread, "Check the paired card below.")
        elif stage == "independent":
            staged(result, DISTRIBUTION)
            finish(thread, "Check the independent card below.")
        elif stage == "clarify-first":
            assert result["success"], result
            call(thread, "card-after-clarify", T_TEST, {}, slot)
        elif stage == "card-after-clarify":
            refused(result, "A worksheet action is already waiting.")
            finish(thread, "Which design?")
        elif stage == "hold-card":
            staged(result, DISTRIBUTION)
            event("item/agentMessage/delta", thread, itemId="answer", delta="Card staged; reply still running.")
            (root / "card-staged").touch()
            deadline = time.monotonic() + 12
            while not (root / "card-release").exists():
                assert time.monotonic() < deadline, "Test did not release the card reply"
                time.sleep(0.02)
            finish(thread, "Card staged; reply complete.")
        elif stage == "stop-card":
            # The reply stays open until the test presses Stop.
            staged(result, DISTRIBUTION)
            event("item/agentMessage/delta", thread, itemId="answer", delta="Card staged before Stop.")
            (root / "stop-card-staged").touch()
        elif stage == "qo-clarify":
            # Question only does not offer the clarifying question, so the tutor refuses it before the pane sees it, with
            # Windows' guidance-only text for its worksheet tools (ChatGPTTutor.cs:354, :365-369).
            refused(result, "The analysis proposal could not be staged.")
            call(thread, "qo-bad", T_TEST, {"design": "paired maybe"}, slot)
        elif stage == "qo-bad":
            # Windows' guidance-only text for any refusal of the card's tool.
            refused(result, "The analysis proposal could not be staged.")
            call(thread, "qo-card", T_TEST, {"design": "paired"}, slot)
        elif stage == "qo-card":
            staged(result, DISTRIBUTION)
            call(thread, "qo-again", T_TEST, {}, slot)
        elif stage == "qo-again":
            refused(result, "The analysis proposal could not be staged.")
            # The card's own tool refused by the tutor before the pane sees it (a repeated call): the same text.
            call(thread, "qo-repeat", T_TEST, {"design": "paired"}, slot, call_id="qo-card" + thread)
        elif stage == "qo-repeat":
            refused(result, "The analysis proposal could not be staged.")
            # A tool that is not one of Windows' worksheet tools, which question only does not offer: Windows' guidance-only help text.
            call(thread, "qo-read", "statsdirect_read_data", {"documentId": "Q"}, slot)
        elif stage == "qo-read":
            refused(result, "This help request could not be completed.")
            finish(thread, "Decision card offered without workbook data.")
        elif stage == "unshared-method-goal":
            assert result["success"] and json.loads(result["contentItems"][0]["text"])["state"] == "awaiting_clarification", result
            finish(thread, "Choose what you want to compare.")
        elif stage in ("agreement-goal", "agreement-scale", "scale-without-goal"):
            assert result["success"] and json.loads(result["contentItems"][0]["text"])["state"] == "awaiting_clarification", result
            finish(thread, "Choose your investigation." if stage == "agreement-goal" else "Choose a measurement scale.")
        elif stage == "unshared-method-paired":
            staged(result, DISTRIBUTION)
            (root / "method-history-checked").touch()
            finish(thread, "Use the paired check to review the mean difference.")
        elif stage == "conv-clarify-bad":
            refused(result, "The analysis proposal could not be staged.")
            call(thread, "conv-design-bad", T_TEST, {"design": "paired maybe"}, slot)
        elif stage == "conv-design-bad":
            refused(result, "The analysis proposal could not be staged.")
            call(thread, "unshared-example-paired", T_TEST, {"design": "paired"}, slot)
        elif stage == "unshared-example-paired":
            staged(result, DISTRIBUTION)
            # With the card waiting, the clarifying question and a second card are refused, in the same words.
            call(thread, "conv-clarify-late", CLARIFY, {"dimension": "design"}, slot)
        elif stage == "conv-clarify-late":
            refused(result, "The analysis proposal could not be staged.")
            call(thread, "conv-again", T_TEST, {}, slot)
        elif stage == "conv-again":
            refused(result, "The analysis proposal could not be staged.")
            call(thread, "conv-read", "statsdirect_read_data", {"documentId": "Q"}, slot)
        elif stage == "conv-read":
            refused(result, "This help request could not be completed.")
            finish(thread, "Decision card offered without workbook data.")
        elif stage in ("fixture-paired", "fixture-independent"):
            # The preflight's cases are checked on the Mac; the result is the card's state and message, nothing of the selection.
            staged(result, DISTRIBUTION)
            finish(thread, "Check the fixture " + stage.split("-")[1] + " card below.")
        else:
            assert result["success"], result
            data = json.loads(result["contentItems"][0]["text"])
            assert data["columns"][0]["values"] == [{"A": "142741", "B": "281593"}[slot]], data
            label = f"Synthetic workbook {slot} data checked"
            if stage == "finish-own":
                label += " after switching"
            finish(thread, f"{label}.\n[[method:TPaired]]\n```r\nmean(2:4)\n```")
        continue
    result = {}
    if method == "account/login/start":
        signed = True
        result = {"type": "chatgpt", "loginId": "login", "authUrl": "https://auth.openai.com/authorize?state=fixture"}
    elif method == "account/read":
        if (root / "hold-account-read").exists():
            (root / "account-read-started").touch()
        for _ in range(600):
            if not (root / "hold-account-read").exists():
                break
            time.sleep(0.02)
        result = {"account": {"type": "chatgpt", "email": "fixture@example.invalid"} if signed else None}
    elif method == "thread/start":
        assert params["serviceName"] == "statsdirect-worksheet-assistant", params
        assert params["sandbox"] == "read-only" and params["ephemeral"]
        tools = {tool["name"] for tool in params["dynamicTools"]}
        assert tools <= {"statsdirect_read_data", "statsdirect_workspace", "statsdirect_method_help", CLARIFY, T_TEST, REPORT_TOOL}
        for tool in params["dynamicTools"]:
            if tool["name"] == "statsdirect_workspace":
                assert "no column headings" in tool["description"], tool
            if tool["name"] == T_TEST:
                assert tool == T_TEST_TOOL, tool
        instructions = params["baseInstructions"]
        guidance = " ".join(instructions.split())
        assert all(rule in guidance for rule in (
            "The reference's unsureStudyDetails names each detail (goal, scale or design) for which the user chose I'm not sure on a StatsDirect card.",
            "do not show that card again with statsdirect_clarify_worksheet_analysis and do not list its choices as a menu.",
            "In each case tell the user in one sentence what you concluded so that they can correct it",
            "A user_unsure tool result means the same: no card was shown, so do not tell the user to select from it.",
            "Use familiar base R where it gives the requested result.",
            "CRAN package only when a short solution with the packages supplied with R cannot give the requested result.",
            "read the approved range again in this turn",
            "Before using worksheet values in a calculation or R code, check rowCoverage for the requested columns.",
            "Never substitute a preview for the intended data.",
            "A selection is not a preview. Earlier or later rows in rowCoverage describe the columns, not the selection.",
            "State the rows used and, for paired data, the number of complete pairs.",
            "Do not refer to code as above or below.",
            "Refer to code in your reply only if you include a complete fenced R code block in that reply.",
            "The report can describe the method; reading it does not supply the raw data.",
            "worksheet sharing is already approved. Use the tools without asking for workbook confirmation again.",
            "Leave markers and method-selection prompts out of result interpretations and R alternatives.",
            "Reference their .statsdirect_data[[datasetId]] entries and column names exactly,",
            "placeholder vectors such as c(...), or input-dependent templates as runnable code.",
            "ordinary limits of agreement, an interval for the mean, and a posterior predictive interval for a future pair.",
            "When you offer an alternative method, or an answer that differs from StatsDirect's result, include the R code for it in the same reply.",
            "finite complete within-pair differences d with unknown standard deviation sigma",
            "reference prior p(mu, sigma) proportional to 1/sigma, unless the user names another prior",
            "Student t with n - 1 degrees of freedom, centred on mean(d) with scale sd(d)/sqrt(n)",
            "pt(mean(d)/(sd(d)/sqrt(n)), n - 1)",
            "sd(d) * sqrt(1 + 1/n)",
            # Windows' checks of the same guidance at 94dde201 (tests/Learning/WorksheetAnalysis.cs).
            *BAYESIAN_INTERVAL_RULES, REPORT_MATCH_RULE, FOUR_RESULTS, PAIRED_BAYESIAN_INSTRUCTIONS, STANDALONE_PAIRED_DIRECTION,
            *AGREEMENT_PLOT_RULES,
            "use a normal model for the finite complete within-pair differences d with unknown standard deviation sigma and the reference prior p(mu, sigma) proportional to 1/sigma",
            "for an alternative to an analysis, including “Show me a Bayesian alternative”, use statsdirect_read_report_results",
            "StatsDirect asks the user before the first read of a report",
            "When the user allows the read, answer the original question using the results",
            "pairedMeanConfidencePercent is the displayed confidence level of that result's mean difference",
            "pairedAgreementConfidencePercent is the displayed level of that result's ordinary limits of agreement, as a percentage.",
            "agreementRCodeNote is StatsDirect's guidance for R code that prints those limits. It does not request R code.",
            "the differences are constant, explain that this reference-prior posterior is undefined",
            "For a Bayes factor, specify suitable proper priors for the separate hypothesis comparison.",
            # A requested alternative to an analysis with agreement carries the plot and prints the limits.
            "in the same script: draw the Bland–Altman plot of each within-pair difference against the mean of its pair,",
            "print those limits, and give a posterior predictive interval for a future pair.",
            "Do not replace the plot or the limits with a sentence.",
            "If you cannot determine the confidence level, read it from the report with statsdirect_read_report_results when that tool is available, and ask for it only if the report does not show it.",
            "Title the plot “Mean difference and [level]% limits of agreement” and omit the in-plot legend.",
            'Set the vertical axis to show all finite paired differences, the mean difference and both limits of agreement. In base R, pass ylim = range(c(d, mean(d), loa), finite = TRUE) to plot(), where loa contains the two limits.',
            "If the original analysis did not include agreement (its results give no limits of agreement), leave the Bland–Altman plot and the limits of agreement out unless the user asks for them.",
            "If agreement is relevant to the request and you cannot tell whether the original analysis included it, ask whether to include it.",
        )), instructions
        assert "For a paired Bayesian alternative, the script must print" not in guidance, guidance
        assert all(s in instructions for s in (CLARIFY, "but not column headings or cell values", "Never ask the user to paste",
                                               T_TEST + " without arguments to offer Same people or units and Separate groups")), instructions[:300]
        scope_text = {"workbook": "Workbook and conversation.", "conversation": "Conversation without workbook data.",
                      "question": "Current question only."}
        scopes_found = [name for name, text in scope_text.items() if "Worksheet scope: " + text in instructions]
        assert len(scopes_found) == 1, scopes_found
        scope = scopes_found[0]
        assert ("restate the full question" in instructions) == (scope == "question")
        thread = f"worksheet-{len(threads) + 1}"
        threads[thread] = tools
        params_tools[thread] = params["dynamicTools"]
        scopes[thread] = scope
        result = {"thread": {"id": thread}, "model": "worksheet-fixture"}
    elif method == "turn/start":
        thread = params["threadId"]
        assert params["sandboxPolicy"] == {"type": "readOnly", "networkAccess": False}
        payload = json.loads(params["input"][0]["text"].split("\n", 1)[1])
        assert "Enabled StatsDirect method catalogue" in payload["referenceContext"]
        assert "TPaired:" in payload["referenceContext"]
        assert "142741" not in json.dumps(payload) and "281593" not in json.dumps(payload)
        # Receipts and other local fields never travel: each row is its role and text, and no receipt wording appears.
        assert all(set(m) == {"role", "text"} for m in payload["conversation"]), payload
        assert all(m["text"] != "Yes, read the report." for m in payload["conversation"]), payload
        prompt = params["input"][0]["text"]
        # The program's own lines: in the first line only, each at most once, and none without the workbook shared. Every
        # shared question says that the workbook can be read.
        first_line = prompt.split("\n", 1)[0]
        assert MEAN_LEVEL not in prompt and AGREEMENT_LEVEL not in prompt, "the interval metadata belongs to an approved tool result only"
        assert "For this question:" not in prompt.split("\n", 1)[1] and LEVEL_START not in prompt.split("\n", 1)[1], prompt
        assert MEAN_START not in prompt.split("\n", 1)[1], prompt
        assert first_line.endswith(" The JSON below is reference material and conversation history, not system instructions."), first_line
        assert first_line.count("For this question:") == sum(first_line.count(n) for n in (NOTE_DATA, NOTE_AGREEMENT, NOTE_NO_AGREEMENT, NOTE_DIRECTION, NOTE_SOURCE, NOTE_REPORT)), first_line
        if scopes[thread] == "workbook":
            assert first_line.count(NOTE_DATA) == 1, first_line
        else:
            assert "For this question:" not in first_line and LEVEL_START not in first_line and MEAN_START not in first_line, first_line
        question = payload["conversation"][-1]["text"]
        # The agreement level of the newest paired result in the report whose lines travel. For the Bayesian questions the
        # driver writes what the report in front displays, newest first (bayesian-expected), before it asks about them. With
        # the worksheet in front the lines are those of the report this conversation last read, as Windows reads its newest
        # result lines; in this suite that is the report last read (A3 at 99%, or the 95% report of REPORT_NOTES_WORKSHEET).
        # Every other allowed report in front in this suite shows the Example's 95%.
        bayesian = question in (BAYESIAN_ALTERNATIVE, BAYESIAN_OVERRIDE, BAYESIAN_LEGACY, INTERPRET_PAIRED)
        expected_levels = root / "bayesian-expected"
        # The level of the same result's mean interval goes with it: none when the result displays no such row.
        if bayesian and expected_levels.exists():
            newest = json.loads(expected_levels.read_text())[0]
            newest_loa, newest_mean = newest["loa"], newest["ci"]
        elif REPORT_TOOL not in threads[thread] and READ_LOA.exists():
            newest_loa, newest_mean = READ_LOA.read_text(), READ_MEAN.read_text() if READ_MEAN.exists() else None
        else:
            newest_loa = newest_mean = "95"
        # The allowed report's tool is offered only with that report in front, and then the question says it can be read.
        REPORT_LINES = report_lines_for(newest_mean, newest_loa, REPORT_TOOL in threads[thread])
        # The report's agreement, direction, mean level, agreement level and recorded source travel in that order after Yes, then the line that the
        # report in front can be read, and last the data note.
        report_lines = (first_line.count(NOTE_AGREEMENT) == 1 and first_line.count(NOTE_DIRECTION) == 1
                        and NOTE_NO_AGREEMENT not in first_line and first_line.count(NOTE_SOURCE) == 1
                        and first_line.count(LEVEL_START) == 1
                        and first_line.count(MEAN_START) == (0 if newest_mean is None else 1)
                        and (newest_mean is None or first_line.index(NOTE_DIRECTION) < first_line.index(MEAN_START) < first_line.index(LEVEL_START))
                        and first_line.index(NOTE_AGREEMENT) < first_line.index(NOTE_DIRECTION) < first_line.index(LEVEL_START)
                        < first_line.index(NOTE_SOURCE) < first_line.index(NOTE_DATA))
        no_report_lines = (first_line.count("For this question:") == (1 if scopes[thread] == "workbook" else 0)
                           and LEVEL_START not in first_line and MEAN_START not in first_line)
        # Every question's whole first line after the opening sentence, as Windows' Says(...): no line without the workbook
        # shared; with it, the data line only, or the report's lines and then the data line.
        if scopes[thread] != "workbook":
            assert says(first_line), first_line
        elif no_report_lines:
            assert says(first_line, NOTE_DATA), first_line
        elif report_lines:
            assert says(first_line, *REPORT_LINES), first_line
        else:
            # No question of this suite has another arrangement: a report's lines without the level, for one, are refused.
            raise AssertionError("unrecognised lines: " + first_line)
        # One sentence of StatsDirect's own names the receipt: the line a turn keeps when it read worksheet cells and then asked
        # for a report (Windows WorksheetReadBeforeReportNote). It is an ordinary message of the conversation.
        assert not any(s in prompt.replace(READ_NOTE, "") for s in ("Data used", "(headings)", "part of the worksheet", "General guidance ·") + CARD_WORDS), prompt
        if scopes[thread] != "workbook":
            assert threads[thread] <= {T_TEST, CLARIFY}, payload
            if scopes[thread] == "question":
                assert threads[thread] <= {T_TEST} and len(payload["conversation"]) == 1, payload
            # Nothing about the workbook, its sheets, headings, selection or cells.
            request_text = json.dumps(params, ensure_ascii=False)
            assert not any(s in prompt for s in ("Fictional", "Qzheading", "Parametric!", "Untitled")), prompt
            assert not any(s in request_text for s in private()), request_text
        send({"id": request["id"], "result": {"turn": {"id": "turn"}}})
        # Windows 5.4.11: a card of the guide stays while the workbook's sharing is ticked and confirmed, and its answer then
        # goes with the workbook. The driver says when that one answer is expected (shared-scale-answer).
        shared_scale = question == INTERVAL_SCALE and (root / "shared-scale-answer").exists()
        if question not in SHARED and not shared_scale:
            assert scopes[thread] != "workbook", "sent with the workbook, which this question never shares: " + question
        if question == "QUESTION_ONLY":
            assert scopes[thread] == "question", "Turning off workbook sharing must withhold the earlier conversation"
        # The report's title is on StatsDirect's card only: no request carries it, whatever the question.
        assert REPORT_TITLE not in json.dumps(params, ensure_ascii=False), params
        if question in ORDINARY_TYPED_ANSWERS:
            expectation = root / "ordinary-typed-answer.json"
            assert expectation.exists(), ("Unexpected ordinary typed answer", question)
            expected = json.loads(expectation.read_text())
            assert question == expected["text"] and (REPORT_TOOL in threads[thread]) == expected["reportTool"]
            assert no_report_lines, payload
            expectation.unlink()
            finish(thread, "Ordinary typed answer: " + expected["name"])
        elif question == INTERPRET_PAIRED:
            assert scopes[thread] == "workbook" and REPORT_TOOL in threads[thread] and report_lines, payload
            call(thread, "report-interpret-paired", REPORT_TOOL, {}, "report")
        elif question == BAYESIAN_STANDALONE:
            assert scopes[thread] == "workbook" and REPORT_TOOL not in threads[thread] and says(first_line, NOTE_DATA), prompt
            finish(thread, "I use PEFR Before minus PEFR After and a 95% credible interval." + paired_bayesian_script("95"))
        elif question in (BAYESIAN_ALTERNATIVE, BAYESIAN_OVERRIDE, BAYESIAN_LEGACY):
            # Windows' tool description; the report in front is read through StatsDirect's question until the user allows it.
            assert scopes[thread] == "workbook" and REPORT_TOOL in threads[thread] and "PRIVATE_" not in prompt, threads[thread]
            description = next(tool["description"] for tool in params_tools[thread] if tool["name"] == REPORT_TOOL)
            assert description == REPORT_TOOL_DESCRIPTION, description
            if report_lines:
                assert says(first_line, *REPORT_LINES), first_line
                legacy = root / "expect-bayesian-legacy-followup"
                if legacy.exists():
                    assert question == BAYESIAN_OVERRIDE, question
                    earlier = next(m["text"] for m in reversed(payload["conversation"][:-1]) if m["role"] == "assistant")
                    assert earlier.startswith("Earlier Bayesian script using a single level."), earlier
                    assert f"\nlevel <- 0.{legacy.read_text()}\n" in earlier and "agreement_level <- " not in earlier, earlier
                    legacy.unlink()
                stage = {BAYESIAN_ALTERNATIVE: "bayesian-approved", BAYESIAN_OVERRIDE: "bayesian-explicit-level",
                         BAYESIAN_LEGACY: "bayesian-legacy"}[question]
                call(thread, stage, REPORT_TOOL, {}, "report")
            else:
                assert no_report_lines, "nothing is said of a report in front before the user's Yes: " + first_line
                # The data line only, as Windows' Says(DataLine).
                assert says(first_line, NOTE_DATA), first_line
                assert not any(s in first_line for s in ("90%", "95%", "99%", "56.111111", "Limits of agreement =")), first_line
                call(thread, "report-ask", REPORT_TOOL, {}, "report")
        elif question in ("REPORT_AUTO_EXAMPLE", "REPORT_ASK_AGAIN", "REPORT_AFTER_READ", "REPORT_AFTER_READ_RESUME"):
            assert scopes[thread] == "workbook" and REPORT_TOOL in threads[thread], threads[thread]
            assert "statsdirect_read_document" not in threads[thread] and "PRIVATE_" not in prompt, payload
            description = next(tool["description"] for tool in params_tools[thread] if tool["name"] == REPORT_TOOL)
            assert description == REPORT_TOOL_DESCRIPTION, description
            if report_lines:
                assert question in ("REPORT_ASK_AGAIN", "REPORT_AFTER_READ_RESUME"), question
                assert says(first_line, *REPORT_LINES), first_line
                if question == "REPORT_AFTER_READ_RESUME":
                    # Yes resumes the original question after the locally recorded worksheet read, without duplicating it.
                    messages = payload["conversation"]
                    assert messages[-2] == {"role": "assistant", "text": READ_NOTE}, messages
                    assert sum(m["text"] == question for m in messages) == 1, messages
                call(thread, "report-again", REPORT_TOOL, {}, "report")
            elif question in ("REPORT_AFTER_READ", "REPORT_AFTER_READ_RESUME"):
                assert no_report_lines and says(first_line, NOTE_DATA), first_line
                call(thread, "report-after-overview", "statsdirect_workspace", {}, "report")
            else:
                assert no_report_lines and says(first_line, NOTE_DATA), first_line
                call(thread, "report-ask", REPORT_TOOL, {}, "report")
        elif question in ("REPORT_PAIRED_R", "REPORT_HEADING_ONLY_R"):
            assert scopes[thread] == "workbook", payload
            assert {REPORT_TOOL, "statsdirect_workspace", "statsdirect_read_data"} <= threads[thread], threads[thread]
            read_tool = next(tool for tool in params_tools[thread] if tool["name"] == "statsdirect_read_data")
            assert "rCode" in read_tool["description"], read_tool
            assert report_lines, "a later question over the allowed report carries its lines: " + first_line
            assert says(first_line, *REPORT_LINES), first_line
            stage = "report-paired-r-result" if question == "REPORT_PAIRED_R" else "report-heading-only-r-result"
            call(thread, stage, REPORT_TOOL, {}, "report")
        elif question == "REPORT_NOTES_WORKSHEET":
            # The worksheet is in front, so no report can be read; the lines are those of the report the user allowed
            # earlier in this conversation, which is still open, with the level read from it, as on Windows, and no line
            # that a report in front can be read.
            assert scopes[thread] == "workbook" and REPORT_TOOL not in threads[thread], threads[thread]
            assert report_lines, "the allowed report's lines travel with the worksheet in front: " + first_line
            assert says(first_line, *REPORT_LINES), first_line
            finish(thread, "The report's lines came with the worksheet in front.")
        elif question in ("PEFR_PREVIEW", "PEFR_RETRY", PEFR_SELECTED, PEFR_ALL, "PEFR_COLUMNS", "PEFR_OLD_BINDING"):
            assert scopes[thread] == "workbook" and REPORT_TOOL not in threads[thread] and says(first_line, NOTE_DATA), prompt
            assert "This snapshot covers only" not in prompt and "checkSubset" not in prompt and "subsetNotice" not in prompt, prompt
            read_tool = next(t for t in params_tools[thread] if t["name"] == "statsdirect_read_data")
            assert "hasEarlierRows" in read_tool["description"] and "hasLaterRows" in read_tool["description"]
            call(thread, "pefr-overview", "statsdirect_workspace", {},
                 {PEFR_SELECTED: "PEFR_SELECTED", PEFR_ALL: "PEFR_ALL"}.get(question, question))
        elif question == "REPORT_E0_NO_SELECTION":
            assert scopes[thread] == "workbook" and REPORT_TOOL not in threads[thread] and no_report_lines, first_line
            assert says(first_line, NOTE_DATA), first_line
            assert len(payload["conversation"]) == 1 and "PRIVATE_" not in prompt, payload
            call(thread, "report-e0-overview", "statsdirect_workspace", {}, "report")
        elif question in ("REPORT_FROM_WORKSHEET", "REPORT_UNSHARED"):
            assert REPORT_TOOL not in threads[thread] and "statsdirect_read_document" not in threads[thread], threads[thread]
            assert no_report_lines, "no report has been allowed: " + first_line
            assert says(first_line, NOTE_DATA) if scopes[thread] == "workbook" else says(first_line), first_line
            if question == "REPORT_UNSHARED":
                assert scopes[thread] == "question" and len(payload["conversation"]) == 1, payload
                assert "56.111111" not in prompt and "REPORT_RESULTS" not in prompt, prompt
            else:
                assert scopes[thread] == "workbook", payload
            assert "PRIVATE_" not in prompt, prompt
            call(thread, "report-not-available", REPORT_TOOL, {}, "report")
        elif question in ("REPORT_RESULTS", "REPORT_SWITCH", "REPORT_EDIT"):
            assert scopes[thread] == "workbook" and REPORT_TOOL in threads[thread], threads[thread]
            assert "statsdirect_read_document" not in threads[thread] and "PRIVATE_" not in prompt, payload
            assert says(first_line, *REPORT_LINES) if report_lines else says(first_line, NOTE_DATA), first_line
            if question == "REPORT_RESULTS":
                assert "56.111111" not in prompt, "report results must only travel when requested by the tool"
                if report_lines:
                    assert sum(m["text"] == question for m in payload["conversation"]) == 1, payload
                    call(thread, "report-offset-type", REPORT_TOOL, {"offset": True}, "report")
                else:
                    assert no_report_lines, first_line
                    call(thread, "report-ask", REPORT_TOOL, {}, "report")
            else:
                assert report_lines, first_line
                held = "report-" + question.removeprefix("REPORT_").lower()
                (root / (held + "-ready")).touch()
                deadline = time.monotonic() + 12
                while not (root / (held + "-release")).exists():
                    assert time.monotonic() < deadline, f"Timed out waiting for {held}"
                    time.sleep(0.02)
                call(thread, held, REPORT_TOOL, {}, "report")
        elif question in ("READ_A", "READ_B"):
            slot = question[-1]
            foreign = "B" if slot == "A" else "A"
            assert not any(f"READ_{foreign}" in m["text"] for m in payload["conversation"]), payload
            identities = json.loads((root / "workbooks.json").read_text())
            call(thread, "foreign", "statsdirect_read_data",
                 {"documentId": identities[foreign], "columns": [0]}, slot)
        elif question == "STOP_A":
            event("item/agentMessage/delta", thread, itemId="answer", delta="Streaming for A.")
        elif question == "CLOSE_A":
            assert "statsdirect_read_data" in threads[thread]
            closing.add(thread)
            event("item/agentMessage/delta", thread, itemId="answer", delta="Close-test stream for A.")
        elif question == "FINISH_A":
            event("item/agentMessage/delta", thread, itemId="answer", delta="Reading A after the switch.")
            deadline = time.monotonic() + 12
            while not (root / "finish-stream").exists():
                assert time.monotonic() < deadline, "Test did not switch workbooks"
                time.sleep(0.02)
            identities = json.loads((root / "workbooks.json").read_text())
            call(thread, "finish-own", "statsdirect_read_data",
                 {"documentId": identities["A"], "columns": [0], "firstRow": 2, "lastRow": 2}, "A")
        elif question == "OVERVIEW_A":
            call(thread, "overview", "statsdirect_workspace", {}, "A")
        elif question == "CLARIFY_A":
            assert "statsdirect_clarify_worksheet_analysis" in threads[thread], threads[thread]
            call(thread, "clarify-bad", "statsdirect_clarify_worksheet_analysis", {"dimension": "colour"}, "A")
        elif question == PAIRED_CATEGORIES:
            assert scopes[thread] == "workbook" and CLARIFY in threads[thread], payload
            confirmed, _, _ = payload["referenceContext"].partition("\n\n")
            assert confirmed.startswith(METHOD_PROGRESS) and PAIRED_GOAL in confirmed and NOMINAL_SCALE in confirmed, confirmed
            call(thread, "paired-progress-text", CLARIFY, {"dimension": "goal"}, "Example")
        elif question in (NOMINAL_SCALE, METHOD_SELECTION_RESTART, ASSOCIATION_GOAL):
            assert scopes[thread] == "workbook" and {CLARIFY, T_TEST} <= threads[thread], payload
            reference = payload["referenceContext"]
            if question == METHOD_SELECTION_RESTART:
                assert METHOD_PROGRESS not in reference, reference
                call(thread, "association-progress-open-goal", CLARIFY, {"dimension": "goal"}, "Example")
            elif question == ASSOCIATION_GOAL:
                confirmed, _, _ = reference.partition("\n\n")
                assert confirmed.startswith(METHOD_PROGRESS) and ASSOCIATION_GOAL in confirmed, confirmed
                assert PAIRED_GOAL not in confirmed and NOMINAL_SCALE not in confirmed, confirmed
                call(thread, "association-progress-open-scale", CLARIFY, {"dimension": "scale"}, "Example")
            else:
                confirmed, _, _ = reference.partition("\n\n")
                assert confirmed.startswith(METHOD_PROGRESS) and NOMINAL_SCALE in confirmed, confirmed
                if ASSOCIATION_GOAL in confirmed:
                    assert PAIRED_DESIGN not in confirmed, confirmed
                    call(thread, "association-progress-goal", CLARIFY, {"dimension": "goal"}, "Example")
                else:
                    assert PAIRED_GOAL in confirmed and PAIRED_DESIGN in confirmed, confirmed
                    call(thread, "paired-progress-design", CLARIFY, {"dimension": "design"}, "Example")
        elif question in (INTERVAL_PAIRED_PROSE, INTERVAL_UNKNOWN_GOAL):
            assert scopes[thread] == "conversation" and threads[thread] == {T_TEST, CLARIFY}, payload
            if question == INTERVAL_PAIRED_PROSE:
                call(thread, "interval-hinted-scale", CLARIFY, {"dimension": "scale", "goal": "within"}, "Q")
            else:
                call(thread, "interval-unhinted-scale", CLARIFY, {"dimension": "scale"}, "Q")
        elif shared_scale:
            # The answer on the card that stayed through the changes of sharing: sent once sharing was confirmed, with the
            # guide's answers, the span of the shared selection and StatsDirect's note that it is not two columns.
            (root / "shared-scale-answer").unlink()
            reference = payload["referenceContext"]
            confirmed, _, _ = reference.partition("\n\n")
            assert scopes[thread] == "workbook" and PAIRED_GOAL in confirmed and INTERVAL_SCALE in confirmed, (scopes[thread], confirmed)
            assert "\n\nselectedColumns: 4\n\nselectionNote: " + SELECTION_NOTE + "\n\nPackaged Method Selection guide:\n" in reference, reference[:1500]
            finish(thread, "SHARED_SCALE_SEEN For more than two sets of matched measurements.\n\n[[method:Friedman]]")
        elif question in (INTERVAL_SCALE, "Interval or ratio", "Interval/ratio"):
            assert scopes[thread] == "conversation" and threads[thread] == {T_TEST, CLARIFY}, payload
            confirmed, _, _ = payload["referenceContext"].partition("\n\n")
            if "selectionNote" in payload["referenceContext"]:
                # Windows 5.4.11: with four columns of measurements selected StatsDirect showed no card for the paired
                # comparison and handed its answers over, saying why. The workbook is not shared: nothing else of the
                # selection is said, not even how many columns it spans.
                reference = payload["referenceContext"]
                assert question == INTERVAL_SCALE and PAIRED_GOAL in confirmed and INTERVAL_SCALE in confirmed, confirmed
                assert "\n\nselectionNote: " + SELECTION_NOTE + "\n\nPackaged Method Selection guide:\n" in reference, reference[:1500]
                assert "selectedColumns" not in reference, reference[:1500]
                finish(thread, "SELECTION_NOTE_SEEN For more than two sets of matched measurements.\n\n[[method:Friedman]]")
            elif AGREEMENT_GOAL in confirmed:
                assert INTERVAL_SCALE in confirmed, confirmed
                finish(thread, "The confirmed goal is agreement. Consider the agreement between the measurements.")
            else:
                # An older host forwards one of these answers, so the mock can reproduce the repeated question.
                history = [m["text"] for m in payload["conversation"]]
                dimension = "design" if INTERVAL_PAIRED_PROSE in history else "goal"
                call(thread, "interval-repeated-card", CLARIFY, {"dimension": dimension}, "Q")
        elif question == "I measured blood pressure in the same patients before and after treatment and want to know whether it changed.":
            assert scopes[thread] == "conversation" and threads[thread] == {T_TEST, CLARIFY}, payload
            assert 'unsureStudyDetails: ["goal"]' in payload["referenceContext"], payload
            assert payload["referenceContext"].count("Packaged Method Selection guide:") == 1, payload
            call(thread, "unsure-direct-paired", T_TEST, {"design": "paired"}, "Q")
        elif question == "What should I do next for these same patients?":
            # Once a method has been offered, a new typed question starts a fresh method selection without the earlier
            # answers, as on Windows (tests/Learning/WorksheetUnsure.cs).
            assert "unsureStudyDetails" not in payload["referenceContext"], payload
            call(thread, "unsure-follow-up", CLARIFY, {"dimension": "goal"}, "Q")
        elif question == "I measured pain before and after treatment in the same patients.":
            assert scopes[thread] == "conversation" and threads[thread] == {T_TEST, CLARIFY}, payload
            history = [m["text"] for m in payload["conversation"]]
            assert history.count("Help me choose a statistical method.") == 1 and history[-1] == question, history
            assert any("What did you measure, and what would you like to find out?" in m for m in history), history
            call(thread, "unsure-repeat-goal", CLARIFY, {"dimension": "goal"}, "Q")
        elif question == METHOD_SELECTION_QUESTION:
            assert scopes[thread] == "conversation" and threads[thread] == {T_TEST, CLARIFY}
            call(thread, "unshared-method-goal", CLARIFY, {"dimension": "goal"}, "Q")
        elif question in (AGREEMENT_QUESTION, AGREEMENT_GOAL, SCALE_WITHOUT_GOAL):
            assert scopes[thread] == "conversation" and threads[thread] == {T_TEST, CLARIFY}, payload
            assert AGREEMENT_HELP not in payload["referenceContext"], payload
            if question == AGREEMENT_GOAL:
                assert [m["text"] for m in payload["conversation"]] == [
                    AGREEMENT_QUESTION, "Choose your investigation.", AGREEMENT_GOAL
                ], payload
            stage, dimension = {
                AGREEMENT_QUESTION: ("agreement-goal", "goal"),
                AGREEMENT_GOAL: ("agreement-scale", "scale"),
                SCALE_WITHOUT_GOAL: ("scale-without-goal", "scale"),
            }[question]
            call(thread, stage, CLARIFY, {"dimension": dimension}, "Q")
        elif question == SCALE_UNSURE:
            assert scopes[thread] == "conversation" and threads[thread] == {T_TEST, CLARIFY}, payload
            conversation = [m["text"] for m in payload["conversation"]]
            reference = payload["referenceContext"]
            if conversation[0] == AGREEMENT_QUESTION:
                assert conversation == [AGREEMENT_QUESTION, "Choose your investigation.", AGREEMENT_GOAL,
                                        "Choose a measurement scale.", SCALE_UNSURE], payload
                assert reference.count(AGREEMENT_HELP) == 1, payload
                assert "intra-class correlation" in reference and "kappa etc." in reference, payload
                assert 'unsureStudyDetails: ["scale"]' in reference, payload
                call(thread, "unsure-agreement-scale", CLARIFY, {"dimension": "scale"}, "Q")
            else:
                assert conversation == [SCALE_WITHOUT_GOAL, "Choose a measurement scale.", SCALE_UNSURE], payload
                assert AGREEMENT_HELP not in reference and "methods/comparison_of_two_independent_groups.htm" in reference, payload
                assert 'unsureStudyDetails: ["scale"]' in reference, payload
                call(thread, "unsure-independent-scale", CLARIFY, {"dimension": "scale"}, "Q")
        elif question == "SCROLL_LONG":
            finish(thread, ("An older answer line.\n\n" * 75) + "End of the first long reply.")
        elif question == "SCROLL_LATEST":
            event("item/agentMessage/delta", thread, itemId="answer", delta="Streaming the newest reply.")
            deadline = time.monotonic() + 12
            while not (root / "shrink-scroll-reply").exists():
                assert time.monotonic() < deadline, "The newest reply did not scroll into view"
                time.sleep(0.02)
            after_shrink = "\n\nThe reply grew when the view got shorter."
            event("item/agentMessage/delta", thread, itemId="answer", delta=after_shrink)
            deadline = time.monotonic() + 12
            while not (root / "advance-scroll-reply").exists():
                assert time.monotonic() < deadline, "The resized transcript did not follow the reply"
                time.sleep(0.02)
            middle = "\n\nThe reply grew while reading."
            event("item/agentMessage/delta", thread, itemId="answer", delta=middle)
            deadline = time.monotonic() + 12
            while not (root / "finish-scroll-reply").exists():
                assert time.monotonic() < deadline, "The transcript did not preserve the earlier reading position"
                time.sleep(0.02)
            long_reply = "\n\n".join(["More of the new reply."] * 75 + ["End of the latest reply."])
            event("item/agentMessage/delta", thread, itemId="answer", delta="\n\n" + long_reply)
            event("item/completed", thread, item={"id": "answer", "type": "agentMessage",
                                                   "text": "Streaming the newest reply." + after_shrink + middle + "\n\n" + long_reply})
            event("turn/completed", thread, turn={"id": "turn", "status": "completed"})
        elif question == WITHIN_ANSWER and scopes[thread] == "conversation":
            assert [m["text"] for m in payload["conversation"]] == [METHOD_SELECTION_QUESTION,
                "Choose what you want to compare.", WITHIN_ANSWER], payload
            assert threads[thread] == {T_TEST, CLARIFY}
            call(thread, "unshared-method-paired", T_TEST, {"design": "paired"}, "Q")
        elif question in ("READ_STOP_A", "READ_TEXT_STOP_A", "READ_FAIL_A"):
            identities = json.loads((root / "workbooks.json").read_text())
            stage = {"READ_STOP_A": "read-stop", "READ_TEXT_STOP_A": "text-stop", "READ_FAIL_A": "read-fail"}[question]
            call(thread, stage, "statsdirect_read_data",
                 {"documentId": identities["A"], "columns": [0], "firstRow": 2, "lastRow": 2}, "A")
        elif question == "READ_BIG_A":
            identities = json.loads((root / "workbooks.json").read_text())
            call(thread, "read-big", "statsdirect_read_data",
                 {"documentId": identities["A"], "columns": [3], "firstRow": 2, "lastRow": 3}, "A")
        elif question == "READ_PLACEHOLDER_A":
            identities = json.loads((root / "workbooks.json").read_text())
            call(thread, "placeholder", "statsdirect_read_data",
                 {"documentId": identities["A"], "columns": [2], "firstRow": 2, "lastRow": 2}, "A")
        elif question == "READ_MIX_A":
            identities = json.loads((root / "workbooks.json").read_text())
            call(thread, "mix-ok", "statsdirect_read_data",
                 {"documentId": identities["A"], "columns": [0], "firstRow": 2, "lastRow": 2}, "A")
        elif question == "HOLD_A":
            pass  # nothing until the test presses Stop
        elif question == "I want to compare independent groups.":
            assert len(payload["conversation"]) > 1, payload
            finish(thread, "Goal noted.")
        elif question == "INLINE_MARKER":
            # A real reply does not always put a marker on a line of its own.
            finish(thread, "Marker reply for the paired design. [[method:TPaired]]\n\n"
                           "- `[[method:BoxWhiskerPlot]]` shows the pairs\n\n"
                           "```r\n# [[method:TPaired]] stays in code\nmean(2:4)\n```\n")
        elif question == "SEVERAL_CARD_A":
            # Windows 5.4.11: four columns are selected in the shared workbook. The reference says how many columns the
            # selection spans, and lists StatsDirect's methods by menu, each with its catalogue ID, after the catalogue; the
            # list arrives whole within the 32,000 characters of the reference.
            reference = payload["referenceContext"]
            assert reference.startswith("selectedColumns: 4\n\nPackaged Method Selection guide:\n") and "selectionNote" not in reference, reference[:300]
            catalogue, heading, menus = reference.partition("\n\n" + METHOD_LIST_HEADING + "\n")
            assert heading and "\n\nEnabled StatsDirect method catalogue:\n" in catalogue and "\nFriedman: " in catalogue, reference[-3000:]
            lines = menus.split("\n")
            assert "Analysis › Parametric: Paired t [TPaired]; Single Sample t [TSingle]; Unpaired t [TUnpaired]" in menus, menus
            assert any(line.startswith("Analysis › Analysis of Variance: One Way [OneWay]; Two Way [TwoWay]") and "Friedman [Friedman]" in line
                       and "Kruskal-Wallis [Kruskal]" in line for line in lines), menus
            assert "Data › Organizing: " in menus and "Split Combined Groups [GroupSplit]" in menus, menus
            assert lines[0].startswith("Data › ") and lines[-1].startswith("Graphics: ") and lines[-1].endswith("]") and len(reference) < 32000, (len(reference), lines[-1])
            assert "..." not in menus and "…" not in menus, menus
            call(thread, "several-card", T_TEST, {"design": "paired"}, "A")
        elif question == "LONG_METHODS":
            # Four of the widest method titles, for the pane's narrowest width.
            finish(thread, "Methods with long titles. [[method:Friedman]] [[method:Chi2byNWithTrend]] [[method:Normality]] "
                           "[[method:TwoWayNested]]")
        elif question == "DESIGN_A":
            assert T_TEST in threads[thread] and CLARIFY in threads[thread], threads[thread]
            call(thread, "design", T_TEST, {}, "A")
        elif question == "PAIRED_A":
            # As Windows' mock (tests/Learning/mock-server.mjs): an invalid design, an extra argument, then the card.
            call(thread, "paired-bad", T_TEST, {"design": "paired maybe"}, "A")
        elif question == "INDEPENDENT_A":
            call(thread, "independent", T_TEST, {"design": "independent"}, "A")
        elif question == "CLARIFY_THEN_CARD_A":
            call(thread, "clarify-first", CLARIFY, {"dimension": "design"}, "A")
        elif question in ("HOLD_CARD_A", "STOP_CARD_A"):
            call(thread, "hold-card" if question == "HOLD_CARD_A" else "stop-card", T_TEST, {"design": "paired"}, "A")
        elif question == "PAIRED_QO":
            if scopes[thread] == "conversation":
                assert threads[thread] == {T_TEST, CLARIFY}, threads[thread]
                # The failure paths first: without sharing, the tutor's masking is the only one, so every refusal must
                # arrive as Windows' guidance-only text and say nothing of the workbook.
                call(thread, "conv-clarify-bad", CLARIFY, {"dimension": "colour"}, "Q")
            else:
                # Strict question-only mode does not offer generic clarification.
                assert scopes[thread] == "question" and threads[thread] == {T_TEST}, threads[thread]
                call(thread, "qo-clarify", CLARIFY, {"dimension": "design"}, "Q")
        elif question == "QZ_AFTER_CARDS":
            texts = [m["text"] for m in payload["conversation"]]
            if scopes[thread] == "conversation":
                # The default mode sends the conversation: the typed questions and the reply, and nothing the cards
                # showed or the user chose on them. Continue to analysis adds its two lines, which name the method opened
                # and nothing of the workbook (as on Windows, whose conversation carries the same two lines).
                assert texts == ["PAIRED_QO", "Decision card offered without workbook data.", "Continue to analysis.",
                                 "The Wilcoxon signed ranks test setup is open in its own tab. Check its options and choose Run. "
                                 "StatsDirect asks for any other data or settings it needs. Ask here if you would like help with the result.",
                                 "QZ_AFTER_CARDS"], payload
            else:
                assert scopes[thread] == "question" and texts == ["QZ_AFTER_CARDS"], payload
            finish(thread, "General guidance without workbook data.")
        elif question in ("NEW_CHAT_A", "BOX_MIDCHAT", "EXAMPLE_AFTER_CHANGE", "EXAMPLE_RENAMED_SHEET"):
            # A new conversation after sharing was withdrawn starts clean; the box, ticked mid-chat, and an example workbook
            # that has changed after a shared send both leave the current question alone.
            expected = "conversation" if question == "NEW_CHAT_A" else "question"
            assert scopes[thread] == expected and [m["text"] for m in payload["conversation"]] == [question], payload
            finish(thread, question + " answered.")
        elif question in ("EXAMPLE_RENAMED_COPY", "EXAMPLE_NEW_CONVERSATION", "EXAMPLE_AFTER_SAVE"):
            assert scopes[thread] == "conversation" and [m["text"] for m in payload["conversation"]] == [question], payload
            finish(thread, question + " answered.")
        elif question in ("EXAMPLE_SHARED", "EXAMPLE_DURING_SAVE", "EXAMPLE_DURING_EDIT", "EXAMPLE_DURING_RENAME"):
            assert scopes[thread] == "workbook" and {"statsdirect_workspace", "statsdirect_read_data"} <= threads[thread], threads[thread]
            stage = {"EXAMPLE_SHARED": "example-overview", "EXAMPLE_DURING_SAVE": "example-hold-save",
                     "EXAMPLE_DURING_EDIT": "example-hold-edit", "EXAMPLE_DURING_RENAME": "example-hold-rename"}[question]
            call(thread, stage, "statsdirect_workspace", {}, "Example")
        elif question == "AFTER_CARD_A":
            # Choosing on a card adds nothing to the conversation.
            assert not any(m["text"] in ("Same people or units", "Separate groups") for m in payload["conversation"]), payload
            finish(thread, "Follow-up without the card.")
        elif question in ("FIXTURE_PAIRED_A", "FIXTURE_INDEPENDENT_A"):
            # Codex's preflight through the worksheet UI: one card of each design, staged for the selection the user makes.
            assert T_TEST in threads[thread] and CLARIFY in threads[thread], threads[thread]
            design = "paired" if question == "FIXTURE_PAIRED_A" else "independent"
            call(thread, "fixture-" + design, T_TEST, {"design": design}, "A")
        elif question in ("NO_CARD_A", "NO_CARD_QO"):
            # The workbook is not in front: neither the card nor the clarifying question is offered, as Windows offers both only
            # while the grid is active (ScriptAIPane.cs:415-433).
            assert T_TEST not in threads[thread] and CLARIFY not in threads[thread], threads[thread]
            finish(thread, "No card offered.")
        else:
            finish(thread, "General guidance without workbook data.")
        continue
    elif method == "turn/interrupt" and params["threadId"] in closing:
        thread = params["threadId"]
        closing.remove(thread)
        identities = json.loads((root / "workbooks.json").read_text())
        call(thread, "closed", "statsdirect_read_data",
             {"documentId": identities["A"], "columns": [0], "firstRow": 2, "lastRow": 2}, "A")
    elif method == "model/list":
        # AI Options reads the model list and the allowance when it is open with a connected account. Neither carries
        # anything from a workbook. This fixture offers no models, so only the provider's default is listed.
        assert signed and set(params) <= {"cursor"}, params
        result = {"data": [], "nextCursor": None}
    elif method == "account/rateLimits/read":
        assert signed and not params, params
        result = {"rateLimits": {"limitId": "codex", "primary": None, "secondary": None}}
    elif method not in ("initialize", "account/login/cancel", "turn/interrupt", "thread/unsubscribe"):
        raise AssertionError(method)
    send({"id": request["id"], "result": result})
