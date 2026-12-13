import Foundation

/// The model choice and the allowance below the panes (the version after Windows 5.3.44; Windows' specification of 12 December
/// 2026): the words, the model list and the saved choice, what thread/start carries, the allowance read and its sparse updates,
/// the sentences for a used-up allowance, a busy service and a withdrawn model, and the early line at 90%. Every account, model
/// and allowance is synthetic (Tests/mock-use-my-ai-server.py); nothing here signs in to a real service.
@main struct AIModelAllowanceTests {
    static func check(_ ok: Bool, _ message: String) {
        guard ok else { print("FAIL: " + message); fflush(stdout); exit(1) }
        print("PASS: " + message); fflush(stdout)
    }
    static func lines(_ file: URL) -> [[String: Any]] {
        let text = (try? String(contentsOf: file, encoding: .utf8)) ?? ""
        return text.split(separator: "\n").compactMap { try? JSONSerialization.jsonObject(with: Data($0.utf8)) as? [String: Any] }
    }
    static func write(_ value: [String: Any], to file: URL) throws {
        try JSONSerialization.data(withJSONObject: value).write(to: file)
    }

    @MainActor static func words() {
        typealias T = AIConnectionText
        check(T.defaultModel(.chatGPT, name: "Fixture Large") == "ChatGPT's default (Fixture Large)"
              && T.defaultModel(.chatGPT, name: nil) == "ChatGPT's default" && T.defaultModel(.chatGPT, name: "") == "ChatGPT's default",
              "the Model row's first entry names the default, or is \"ChatGPT's default\" when none is known")
        check(T.modelWithdrawn(.chatGPT, model: "Fixture Small", sendAgain: true)
                == "ChatGPT no longer offers Fixture Small. StatsDirect has gone back to ChatGPT's default. Choose Send again."
              && T.modelWithdrawn(.chatGPT, model: "Fixture Small", sendAgain: false)
                == "ChatGPT no longer offers Fixture Small. StatsDirect has gone back to ChatGPT's default.",
              "a withdrawn model, after a question and in AI Options")
        check(T.modelNotOffered(.chatGPT, model: "Fixture Small") == "ChatGPT no longer offers Fixture Small. Choose Send again.",
              "a model that failed after the user had chosen another: nothing is said of going back to the default")
        check(T.line("  Fixture\u{07} Large\n\u{200B} ") == "Fixture Large" && T.line("\n\t ") == nil && T.line(nil) == nil
              && T.line(String(repeating: "a", count: 120)) == String(repeating: "a", count: 120)
              && T.line(String(repeating: "a", count: 121)) == String(repeating: "a", count: 119) + "…"
              && T.line(String(repeating: "b", count: 3000), maximum: 2048)?.count == 2048,
              "ChatGPT's text is cleaned to one line: no control or invisible formatting characters, trimmed, and cut with an ellipsis")
        check(T.usableModelName("fixture-model") && !T.usableModelName("") && !T.usableModelName("  ") && T.usableModelName("", allowBlank: true)
              && T.usableModelName("  ", allowBlank: true) && !T.usableModelName("\t", allowBlank: true) && T.usableModelName(String(repeating: "m", count: 256))
              && !T.usableModelName(String(repeating: "m", count: 257)) && !T.usableModelName("fixture\u{07}model"),
              "a model id or name is usable when it is not blank, has at most 256 characters and no control character")
        let when = Date(timeIntervalSince1970: 1_797_085_800)   // Saturday 12 December 2026, 14:30 UTC
        let utc = TimeZone(identifier: "UTC")!, british = Locale(identifier: "en_GB"), american = Locale(identifier: "en_US")
        let day = T.day(when, locale: british, timeZone: utc), time = T.time(when, locale: british, timeZone: utc)
        check(day.contains("Saturday") && day.contains("12") && day.contains("December") && !day.contains("2026") && time == "14:30",
              "the day is the weekday, day and month with no year, and the time is short (en_GB: \(day) at \(time))")
        let americanDay = T.day(when, locale: american, timeZone: utc), americanTime = T.time(when, locale: american, timeZone: utc)
        check(americanDay.contains("Saturday") && americanDay.contains("December") && americanTime.hasPrefix("2:30") && americanTime.hasSuffix("PM"),
              "day and time follow this Mac's format (en_US: \(americanDay) at \(americanTime))")
        check(T.day(when, locale: british, timeZone: TimeZone(identifier: "Asia/Tokyo")!).contains("Saturday")
              && T.time(when, locale: british, timeZone: TimeZone(identifier: "Asia/Tokyo")!) == "23:30", "day and time are local time")
        let local = "ChatGPT reports that it resets on \(T.day(when)) at \(T.time(when))."
        check(T.allowanceUsedUp(.chatGPT, resets: when) == "You have used up your ChatGPT allowance. " + local
              && T.allowanceUsedUp(.chatGPT, resets: nil) == "You have used up your ChatGPT allowance.",
              "a used-up allowance, with and without a reported reset time")
        check(T.busy(.chatGPT) == "ChatGPT is busy. Try again in a moment.", "a short rate limit or an overloaded service")
        check(T.allowanceNearlyUsed(.chatGPT, percent: 93, resets: when)
                == "You have used 93% of your ChatGPT allowance. " + local + " A smaller model may use less of it: choose one in AI Options."
              && T.allowanceNearlyUsed(.chatGPT, percent: 90, resets: nil)
                == "You have used 90% of your ChatGPT allowance. A smaller model may use less of it: choose one in AI Options.",
              "the early line, with and without a reset time")
        check(T.questionBack == "Your question is back in the question box.", "the sentence a pane adds when it has put the question back")
        let usedUp = ChatGPTTutor.Failure(message: T.allowanceUsedUp(.chatGPT, resets: nil), kind: .allowanceUsedUp)
        let withdrawn = ChatGPTTutor.Failure(message: T.modelWithdrawn(.chatGPT, model: "M", sendAgain: true), kind: .modelWithdrawn)
        check(T.failure(usedUp, questionBack: true) == "You have used up your ChatGPT allowance. Your question is back in the question box."
              && T.failure(usedUp, questionBack: false) == "You have used up your ChatGPT allowance."
              && T.failure(ChatGPTTutor.Failure(message: T.busy(.chatGPT), kind: .busy), questionBack: true)
                == "ChatGPT is busy. Try again in a moment. Your question is back in the question box."
              && T.failure(withdrawn, questionBack: true) == withdrawn.message
              && T.failure(ChatGPTTutor.Failure(message: "Another failure."), questionBack: true) == "Another failure.",
              "the question-back sentence is added to the allowance and busy sentences only, and only when the question was put back")
        let names: [(Int?, String?)] = [(nil, nil), (0, nil), (59, "1-hour"), (60, "1-hour"), (300, "5-hour"), (1439, "23-hour"), (1440, "Daily"),
                                        (2880, "2-day"), (4320, "3-day"), (10080, "Weekly"), (20160, "14-day"), (40320, "Monthly"),
                                        (43200, "Monthly"), (44640, "Monthly"), (44641, "31-day")]
        check(names.allSatisfy { T.windowName(minutes: $0.0) == $0.1 }, "a window's name from its length: hours, Daily, Weekly, Monthly or days")
        check(T.allowanceLine(AIAllowanceWindow(usedPercent: 42.9, minutes: 300, resets: when)) == "5-hour: 42% used, resets on \(T.day(when)) at \(T.time(when))"
              && T.allowanceLine(AIAllowanceWindow(usedPercent: 7, minutes: 10080, resets: nil)) == "Weekly: 7% used"
              && T.allowanceLine(AIAllowanceWindow(usedPercent: 130, minutes: nil, resets: nil)) == "100% used"
              && T.allowanceLine(AIAllowanceWindow(usedPercent: -4, minutes: nil, resets: when)) == "0% used, resets on \(T.day(when)) at \(T.time(when))",
              "an Allowance line: the window, the percentage rounded down from 0 to 100, and the reset time when reported")
        let both = AIAllowance(primary: AIAllowanceWindow(usedPercent: 1, minutes: 10080, resets: nil), secondary: AIAllowanceWindow(usedPercent: 2, minutes: 300, resets: nil))
        let unnamed = AIAllowance(primary: AIAllowanceWindow(usedPercent: 1, minutes: nil, resets: nil), secondary: AIAllowanceWindow(usedPercent: 2, minutes: 300, resets: nil))
        check(both.windows.map(\.slot) == ["secondary", "primary"] && unnamed.windows.map(\.slot) == ["secondary", "primary"]
              && AIAllowance(primary: nil, secondary: nil).windows.isEmpty, "the shorter window comes first, and a window with no length after those with one")
        check(ChatGPTTutor.codexErrorInfo(["message": "x", "codexErrorInfo": "usageLimitExceeded"]) == "usageLimitExceeded"
              && ChatGPTTutor.codexErrorInfo(["codexErrorInfo": ["httpConnectionFailed": ["httpStatusCode": 502]]]) == "httpConnectionFailed"
              && ChatGPTTutor.codexErrorInfo(["code": -32603, "message": "x", "data": ["codexErrorInfo": "serverOverloaded"]]) == "serverOverloaded"
              && ChatGPTTutor.codexErrorInfo(["message": "usage limit 429"]) == nil, "the component's error value is read as a name, with details or under data")
        check(AIAllowanceWindow(usedPercent: nil, minutes: 300, resets: when).percent == nil
              && AIAllowance(primary: AIAllowanceWindow(usedPercent: nil, minutes: 300, resets: when), secondary: AIAllowanceWindow(usedPercent: 5, minutes: 10080, resets: nil)).windows.map(\.slot) == ["secondary"],
              "a window that reports no percentage is not shown")
        let text = "You have hit a usage limit (429). Your quota resets later."
        check(ChatGPTTutor.providerError(["message": text, "codexErrorInfo": "policyCapacityUnavailable"]).kind == .busy
              && ChatGPTTutor.providerError(["message": text, "codexErrorInfo": ["responseTooManyFailedAttempts": ["httpStatusCode": 429]]]).message == T.busy(.chatGPT)
              && ChatGPTTutor.providerError(["code": -32603, "message": text, "data": ["codexErrorInfo": ["responseTooManyFailedAttempts": ["httpStatusCode": 429]]]]).kind == .busy
              && ChatGPTTutor.providerError(["message": "gave up", "codexErrorInfo": ["responseTooManyFailedAttempts": ["httpStatusCode": 500]]]).kind == nil
              && ChatGPTTutor.providerError(["message": "gave up", "codexErrorInfo": ["responseTooManyFailedAttempts": ["httpStatusCode": NSNull()]]]).message == ChatGPTTutor.couldNotComplete,
              "no capacity under a policy, and a rate limit (429) that outlasted the retries, are told as busy; other exhausted retries are not")
        check(ChatGPTTutor.providerError(["message": text]).kind == nil && ChatGPTTutor.providerError(["message": text]).message == ChatGPTTutor.couldNotComplete
              && ChatGPTTutor.providerError(["message": text, "codexErrorInfo": NSNull()]).message == ChatGPTTutor.couldNotComplete,
              "the words usage, limit, 429 and quota no longer make a failure a used-up allowance: only the component's own value does")
        check(ChatGPTTutor.providerError(["message": text, "codexErrorInfo": "rateLimitExceeded"]).message == T.busy(.chatGPT)
              && ChatGPTTutor.providerError(["message": text, "codexErrorInfo": "serverOverloaded"]).kind == .busy
              && ChatGPTTutor.providerError(["message": text, "codexErrorInfo": "usageLimitExceeded"]).kind == .allowanceUsedUp
              && ChatGPTTutor.providerError(["message": text, "codexErrorInfo": "modelNotFound"]).kind == .modelWithdrawn,
              "a short rate limit is told as busy, not as a used-up allowance, whatever the error's text says")
        let other = ChatGPTTutor.providerError(["message": text, "codexErrorInfo": "internalServerError"])
        check(other.kind == nil && other.message == ChatGPTTutor.couldNotComplete
              && ChatGPTTutor.providerError(["message": "stream closed", "codexErrorInfo": ["responseStreamDisconnected": ["httpStatusCode": 500]]]).message == ChatGPTTutor.couldNotComplete,
              "any other failure keeps the sentences it had")
        let unauthorized = ChatGPTTutor.providerError(["message": text, "codexErrorInfo": "unauthorized"])
        let nested = ChatGPTTutor.providerError(["code": -32603, "message": "refused", "data": ["codexErrorInfo": "unauthorized"]])
        check(unauthorized.message == ChatGPTTutor.signInNeedsChecking && unauthorized.kind == nil && !unauthorized.refusedSignIn,
              "the typed kind unauthorized gives the sign-in sentence, without ending the sign-in")
        check(nested.message == ChatGPTTutor.signInNeedsChecking, "the typed kind unauthorized is read from a request's error as well")
        let worded = ["workspace routing discovery unauthorized (401)", "401 Unauthorized", "login required", "authentication failed",
                      "403 Forbidden", "no access under this plan"]
        for words in worded {
            let untyped = ChatGPTTutor.providerError(["message": words])
            let typedOther = ChatGPTTutor.providerError(["message": words, "codexErrorInfo": "internalServerError"])
            check(untyped.message == ChatGPTTutor.couldNotComplete && typedOther.message == ChatGPTTutor.couldNotComplete && !untyped.refusedSignIn,
                  "words select no sentence of their own: \(words)")
        }
        check(ChatGPTTutor.couldNotComplete == "ChatGPT could not complete the reply. Check your connection and account access, then try again.",
              "the general sentence is the one Windows shows")
        // The refused sign-in is told only by the component's relogin action or by one of its five sentences for a sign-in
        // it can no longer renew, at the start of the message (as on Windows). Any other message that begins the same way
        // keeps the saved sign-in and gets the general sentence.
        check(ChatGPTTutor.signInRefusals.count == 5 && Set(ChatGPTTutor.signInRefusals).count == 5
              && ChatGPTTutor.signInRefusals.allSatisfy { $0.hasPrefix("Your access token could not be refreshed") && $0.hasSuffix(".") },
              "there are five sentences for a sign-in that cannot be renewed")
        for sentence in ChatGPTTutor.signInRefusals {
            let alone = ChatGPTTutor.providerError(["code": -32603, "message": sentence])
            let followed = ChatGPTTutor.providerError(["code": -32603, "message": sentence + " Please log out and sign in again."])
            check(alone.message == ChatGPTTutor.signInEnded && alone.refusedSignIn && followed.message == ChatGPTTutor.signInEnded && followed.refusedSignIn,
                  "a refused sign-in is told by this sentence, alone or followed by more: \(sentence)")
            let later = ChatGPTTutor.providerError(["code": -32603, "message": "Error: " + sentence])
            check(later.message == ChatGPTTutor.couldNotComplete && !later.refusedSignIn, "the sentence counts only at the start of the message: \(sentence)")
        }
        let notRefusals = ["Your access token could not be refreshed because the service is temporarily unavailable.",
                           "Your access token could not be refreshed", "Your access token could not be refreshed.",
                           "Your access token could not be refreshed. Try again later.",
                           "Your access token could not be refreshed because your refresh token was not found.",
                           "your access token could not be refreshed because your refresh token was revoked."]
        for words in notRefusals {
            let kept = ChatGPTTutor.providerError(["code": -32603, "message": words])
            check(kept.message == ChatGPTTutor.couldNotComplete && !kept.refusedSignIn && !ChatGPTTutor.refusesSignIn(["message": words]),
                  "another message about the access token keeps the saved sign-in and gets the general sentence: \(words)")
        }
        let relogin = ChatGPTTutor.providerError(["code": -32600, "message": notRefusals[0], "data": ["action": "relogin"]])
        check(relogin.message == ChatGPTTutor.signInEnded && relogin.refusedSignIn
              && !ChatGPTTutor.refusesSignIn(["message": "Sign in again.", "data": ["action": "retry"]]),
              "the component's relogin action tells a refused sign-in whatever the message says, and no other action does")
    }

    @MainActor static func main() async throws {
        let args = CommandLine.arguments
        let mockServer = URL(fileURLWithPath: args[1]), work = URL(fileURLWithPath: args[2]), resources = URL(fileURLWithPath: args[3])
        if args.last == "--restore-effort" {
            let tutor = ChatGPTTutor(executable: mockServer, storage: work, resources: resources)
            _ = try await tutor.converse(context: "", messages: [["role": "user", "text": "FIRST_AFTER_RESTART"]])
            tutor.shutdown()
            return
        }
        let manager = FileManager.default
        let home = work.appendingPathComponent("chatgpt-mock")
        try manager.createDirectory(at: home, withIntermediateDirectories: true)
        let log = home.appendingPathComponent("requests.jsonl"), auth = home.appendingPathComponent("auth.json")
        let controlFile = home.appendingPathComponent("control.json")
        func requests(_ method: String) -> [[String: Any]] { lines(log).filter { $0["method"] as? String == method } }
        func calls(_ method: String) -> Int { requests(method).count }
        func control(_ value: [String: Any]) throws { try write(value, to: controlFile) }
        func lastStart() -> [String: Any] { requests("thread/start").last?["params"] as? [String: Any] ?? [:] }
        UserDefaults.standard.set(false, forKey: "DisableOnlineTutor")
        AIModelPreference.chosen = nil
        defer { AIModelPreference.chosen = nil }

        words()

        // The saved choice: the id and the display name it had, for this user and not for one account.
        AIModelPreference.chosen = ("fixture-small-id", "Fixture Small")
        check(AIModelPreference.chosen?.id == "fixture-small-id" && AIModelPreference.chosen?.name == "Fixture Small"
              && UserDefaults.standard.string(forKey: "aiModelID") == "fixture-small-id" && UserDefaults.standard.string(forKey: "aiModelName") == "Fixture Small",
              "the choice is saved as the model's id and the display name it had")
        AIModelPreference.chosen = nil
        check(AIModelPreference.chosen == nil && UserDefaults.standard.object(forKey: "aiModelID") == nil && UserDefaults.standard.object(forKey: "aiModelName") == nil,
              "the provider's default saves nothing")

        try write(["account": "a"], to: auth)
        let tutor = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        var changes = 0
        tutor.changed = { changes += 1 }
        try await tutor.refreshAccount()
        check(tutor.account != nil && tutor.models == nil && tutor.allowance == nil && calls("model/list") == 0 && calls("account/rateLimits/read") == 0,
              "connecting reads neither the model list nor the allowance")
        func ask(_ question: String) async throws -> ChatGPTTutor.Reply {
            try await tutor.converse(context: "", messages: [["role": "user", "text": question]], recipient: tutor.recipient)
        }
        func failure(_ question: String) async -> ChatGPTTutor.Failure? {
            do { _ = try await ask(question); return nil } catch { return error as? ChatGPTTutor.Failure }
        }

        // With no choice saved, a question carries no model and reads no list.
        var reply = try await ask("FIRST_QUESTION")
        check(lastStart()["model"] == nil && reply.model == "fixture-model" && calls("model/list") == 0 && calls("account/rateLimits/read") == 0,
              "with no choice saved, thread/start carries no model, the account's default answers, and nothing else is read")
        check(tutor.takeAllowanceWarning() == nil, "with no allowance reported there is no early line")
        // The model that answers is told as the reply begins, cleaned to one line; with none given the label names none.
        var reported: [String] = []
        try control(["threadModel": "  fixture\u{07}-large\n" + String(repeating: "x", count: 200)])
        reply = try await tutor.converse(context: "", messages: [["role": "user", "text": "MODEL_NAME_QUESTION"]], recipient: tutor.recipient,
                                         modelReported: { reported.append($0) })
        check(reply.model == "fixture-large" + String(repeating: "x", count: 106) + "…" && reply.model.count == 120 && reported == [reply.model],
              "the model's name from thread/start is cleaned to one line of at most 120 characters, and is told when the reply begins")
        try control(["threadModel": NSNull()])
        reply = try await tutor.converse(context: "", messages: [["role": "user", "text": "NO_MODEL_NAME_QUESTION"]], recipient: tutor.recipient,
                                         modelReported: { reported.append($0) })
        check(reply.model == "" && reported.last == "", "with no model named by ChatGPT the reply names none")
        try control([:])

        // The list: both pages, in order, without the hidden model.
        let listRead = await tutor.refreshModels()
        check(listRead, "model/list is read")
        let listed = tutor.models ?? []
        check(listed.map(\.id) == ["fixture-model", "fixture-small-id", "fixture-mini"] && listed.map(\.name) == ["Fixture Large", "Fixture Small", "Fixture Mini"]
              && listed.map(\.isDefault) == [true, false, false] && listed[1].slug == "fixture-small" && listed[1].help == "A smaller synthetic model."
              && calls("model/list") == 2 && (requests("model/list").last?["params"] as? [String: Any])?["cursor"] as? String == "2",
              "the list follows nextCursor, keeps the provider's order and leaves out the hidden model")

        // A chosen model goes with the next question, by the model's own name; the reply names what answered.
        AIModelPreference.chosen = ("fixture-small-id", "Fixture Small")
        reply = try await ask("QUESTION_FOR_SMALL")
        check(lastStart()["model"] as? String == "fixture-small" && reply.model == "fixture-small" && calls("model/list") == 2,
              "a chosen model is sent with the next question (model/list's model for the saved id), with no further list read")

        // The allowance: one read, the rateLimits bucket only.
        let soon = 1_797_085_800.0, later = 1_797_600_000.0
        try control(["rateLimits": ["limitId": "codex", "primary": ["usedPercent": 42, "windowDurationMins": 300, "resetsAt": soon],
                                    "secondary": ["usedPercent": 91, "windowDurationMins": 10080, "resetsAt": later]]])
        let allowanceRead = await tutor.refreshAllowance()
        check(allowanceRead && calls("account/rateLimits/read") == 1, "account/rateLimits/read is read once")
        check(tutor.allowance?.primary == AIAllowanceWindow(usedPercent: 42, minutes: 300, resets: Date(timeIntervalSince1970: soon))
              && tutor.allowance?.secondary == AIAllowanceWindow(usedPercent: 91, minutes: 10080, resets: Date(timeIntervalSince1970: later))
              && tutor.allowance?.limitID == "codex", "the allowance is the rateLimits of the read; other limits are not taken")

        // The early line: once for a window, in this run.
        let early = AIConnectionText.allowanceNearlyUsed(.chatGPT, percent: 91, resets: Date(timeIntervalSince1970: later))
        check(tutor.takeAllowanceWarning() == early && tutor.takeAllowanceWarning() == nil, "the early line names the window at 90% or more, and shows once for it")

        // A sparse update is merged into the last read; one for another limit is left out.
        try control(["rateLimitsUpdate": ["limitId": "codex", "primary": ["usedPercent": 95], "secondary": nil]])
        _ = try await ask("LIMITS_UPDATE one")
        check(tutor.allowance?.primary == AIAllowanceWindow(usedPercent: 95, minutes: 300, resets: Date(timeIntervalSince1970: soon))
              && tutor.allowance?.secondary?.usedPercent == 91 && calls("account/rateLimits/read") == 1,
              "account/rateLimits/updated is merged into the last read: what it leaves out is kept, and nothing is read again")
        check(tutor.takeAllowanceWarning() == AIConnectionText.allowanceNearlyUsed(.chatGPT, percent: 95, resets: Date(timeIntervalSince1970: soon))
              && tutor.takeAllowanceWarning() == nil, "the other window reaching 90% has its own early line, once")
        try control(["rateLimitsUpdate": ["limitId": "codex_other", "primary": ["usedPercent": 3], "secondary": ["usedPercent": 4]]])
        _ = try await ask("LIMITS_UPDATE another limit")
        check(tutor.allowance?.primary?.usedPercent == 95 && tutor.allowance?.secondary?.usedPercent == 91, "an update for another of the account's limits is not merged")
        // A window that has reset (a new reset time) is a new window for the early line. With both due, the higher percentage
        // is named; with equal percentages, the one that resets later; one showing covers both.
        try control(["rateLimitsUpdate": ["limitId": "codex", "primary": ["usedPercent": 96, "resetsAt": soon + 18_000], "secondary": ["usedPercent": 97, "resetsAt": later + 604_800]]])
        _ = try await ask("LIMITS_UPDATE both")
        check(tutor.takeAllowanceWarning() == AIConnectionText.allowanceNearlyUsed(.chatGPT, percent: 97, resets: Date(timeIntervalSince1970: later + 604_800))
              && tutor.takeAllowanceWarning() == nil, "with both windows due the higher percentage is named, and one showing covers both")
        try control(["rateLimitsUpdate": ["limitId": "codex", "primary": ["usedPercent": 92.5, "resetsAt": soon + 36_000], "secondary": ["usedPercent": 92.5, "resetsAt": later + 1_209_600]]])
        _ = try await ask("LIMITS_UPDATE equal")
        check(tutor.takeAllowanceWarning(for: "another-recipient") == nil, "the early line is only for the account the reply was asked as")
        check(tutor.takeAllowanceWarning(for: tutor.recipient) == AIConnectionText.allowanceNearlyUsed(.chatGPT, percent: 92, resets: Date(timeIntervalSince1970: later + 1_209_600)),
              "with equal percentages the window that resets later is named")
        try control(["rateLimitsUpdate": ["limitId": "codex", "primary": ["usedPercent": 93.9, "resetsAt": soon + 72_000], "secondary": ["usedPercent": 93.2, "resetsAt": later + 2_419_200]]])
        _ = try await ask("LIMITS_UPDATE fractions")
        check(tutor.takeAllowanceWarning() == AIConnectionText.allowanceNearlyUsed(.chatGPT, percent: 93, resets: Date(timeIntervalSince1970: soon + 72_000)),
              "the higher percentage is judged before rounding down")
        try control(["rateLimitsUpdate": ["limitId": "codex", "primary": ["usedPercent": 100, "resetsAt": soon + 54_000], "secondary": ["usedPercent": 89.9, "resetsAt": later + 1_814_400]]])
        _ = try await ask("LIMITS_UPDATE outside")
        check(tutor.takeAllowanceWarning() == nil, "under 90%, and at 100%, there is no early line")

        // The allowance is used up: a fresh read gives the reset time of the window that is full.
        try control(["rateLimits": ["limitId": "codex", "primary": ["usedPercent": 100, "windowDurationMins": 300, "resetsAt": soon],
                                    "secondary": ["usedPercent": 60, "windowDurationMins": 10080, "resetsAt": later]]])
        var reads = calls("account/rateLimits/read")
        var failed = await failure("FAIL_USAGE one window")
        check(failed?.kind == .allowanceUsedUp && failed?.message == AIConnectionText.allowanceUsedUp(.chatGPT, resets: Date(timeIntervalSince1970: soon))
              && calls("account/rateLimits/read") == reads + 1, "a used-up allowance is read afresh and told with the full window's reset time")
        try control(["rateLimits": ["limitId": "codex", "primary": ["usedPercent": 100, "windowDurationMins": 300, "resetsAt": soon],
                                    "secondary": ["usedPercent": 100, "windowDurationMins": 10080, "resetsAt": later]]])
        failed = await failure("FAIL_USAGE both windows")
        check(failed?.message == AIConnectionText.allowanceUsedUp(.chatGPT, resets: Date(timeIntervalSince1970: later)), "with both windows full, the later reset is told")
        try control(["rateLimits": ["limitId": "codex", "primary": ["usedPercent": 100, "windowDurationMins": 300, "resetsAt": NSNull()], "secondary": NSNull()]])
        failed = await failure("FAIL_USAGE no time")
        check(failed?.message == "You have used up your ChatGPT allowance.", "with no reset time reported the sentence has none")
        try control(["rateLimitsRead": "error"])
        failed = await failure("FAIL_USAGE read fails")
        check(failed?.kind == .allowanceUsedUp && failed?.message == "You have used up your ChatGPT allowance.", "if the read fails the sentence has no time")

        // Busy: a short rate limit or an overloaded service; no read.
        try control([:])
        reads = calls("account/rateLimits/read")
        failed = await failure("FAIL_RATE")
        let overloaded = await failure("FAIL_OVERLOAD")
        check(failed?.kind == .busy && failed?.message == "ChatGPT is busy. Try again in a moment." && overloaded?.message == failed?.message
              && calls("account/rateLimits/read") == reads, "a short rate limit and an overloaded service are told as busy, with no allowance read")

        // A withdrawn model: the choice is cleared and the sentence names it; the next question goes to the default.
        check(AIModelPreference.chosen?.id == "fixture-small-id", "the choice is unchanged by those failures")
        try control(["withdrawn": ["fixture-small"]])
        failed = await failure("QUESTION_FOR_A_WITHDRAWN_MODEL")
        check(failed?.kind == .modelWithdrawn && failed?.message == "ChatGPT no longer offers Fixture Small. StatsDirect has gone back to ChatGPT's default. Choose Send again."
              && AIModelPreference.chosen == nil && tutor.models == nil
              && tutor.modelNotice == "ChatGPT no longer offers Fixture Small. StatsDirect has gone back to ChatGPT's default.",
              "a model the provider no longer offers clears the choice and is named by its saved display name; AI Options will say so, and the list is read afresh when next needed")
        reply = try await ask("QUESTION_AFTER_WITHDRAWAL")
        check(lastStart()["model"] == nil && reply.model == "fixture-model", "the next question goes to the provider's default")
        failed = await failure("FAIL_MODEL with no choice")
        check(failed?.kind == nil && failed?.message == ChatGPTTutor.couldNotComplete, "the default failing so is told as any other failure")

        // A saved choice is checked against the list once for each connection, before its first question.
        try control([:])
        tutor.shutdown()
        AIModelPreference.chosen = ("fixture-retired", "Fixture Retired")
        var lists = calls("model/list")
        let second = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        reply = try await second.converse(context: "", messages: [["role": "user", "text": "QUESTION_WITH_A_RETIRED_CHOICE"]])
        check(calls("model/list") == lists + 2 && AIModelPreference.chosen == nil && lastStart()["model"] == nil && reply.model == "fixture-model"
              && second.modelNotice == "ChatGPT no longer offers Fixture Retired. StatsDirect has gone back to ChatGPT's default.",
              "a saved model the list no longer has is cleared before the first question, which goes to the default, and AI Options will say so")
        AIModelPreference.chosen = ("fixture-mini", "Fixture Mini")
        lists = calls("model/list")
        reply = try await second.converse(context: "", messages: [["role": "user", "text": "QUESTION_FOR_MINI"]])
        check(calls("model/list") == lists && lastStart()["model"] as? String == "fixture-mini" && reply.model == "fixture-mini",
              "the list is not read again for the connection's later questions")

        // The account changes: what was read for the earlier one goes.
        try control(["rateLimits": ["limitId": "codex", "primary": ["usedPercent": 10, "windowDurationMins": 300, "resetsAt": soon], "secondary": NSNull()]])
        _ = await second.refreshAllowance()
        check(second.models != nil && second.allowance != nil, "the list and the allowance are kept while the account stays")
        try write(["account": "b"], to: auth); try await second.refreshAccount()
        check(second.models == nil && second.allowance == nil && second.modelNotice == nil && AIModelPreference.chosen?.id == "fixture-mini",
              "another account: the list and the allowance are forgotten, and the choice, which is this user's, stays")
        second.shutdown()

        // The list cannot be read: the saved choice is still sent, by its id.
        try control(["modelList": "error"])
        AIModelPreference.chosen = ("fixture-small-id", "Fixture Small")
        let third = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        lists = calls("model/list")
        reply = try await third.converse(context: "", messages: [["role": "user", "text": "QUESTION_WITHOUT_A_LIST"]])
        check(calls("model/list") == lists + 1 && third.models == nil && AIModelPreference.chosen?.id == "fixture-small-id"
              && lastStart()["model"] as? String == "fixture-small-id", "when the list cannot be read the saved choice stays and is still sent")
        lists = calls("model/list")
        _ = try await third.converse(context: "", messages: [["role": "user", "text": "SECOND_QUESTION_WITHOUT_A_LIST"]])
        check(calls("model/list") == lists, "a list that could not be read is not tried again before each question")
        let readAgain = await third.refreshModels()
        check(!readAgain && third.models == nil, "a failed read leaves the list unknown")
        third.shutdown()

        // Signing out forgets too.
        try control([:])
        AIModelPreference.chosen = nil
        let fourth = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        try await fourth.refreshAccount()
        _ = await fourth.refreshModels(); _ = await fourth.refreshAllowance()
        check(fourth.models?.count == 3, "the list is read for the new connection")
        try await fourth.signOut()
        let forgotten = fourth.models == nil && fourth.allowance == nil
        let listedSignedOut = await fourth.refreshModels(), allowanceSignedOut = await fourth.refreshAllowance()
        check(forgotten && !listedSignedOut && !allowanceSignedOut,
              "signing out forgets the list and the allowance, and nothing is read while signed out")
        fourth.shutdown()

        // Sign Out chosen while the list is still being read: nothing more is asked for the account that is leaving. (The
        // fixture, like the service, has no list for a signed-out connection: a request after the sign-out would end it.)
        try write(["account": "a"], to: auth)
        let fifth = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        try await fifth.refreshAccount()
        lists = calls("model/list")
        let reading = Task { @MainActor in await fifth.refreshModels() }
        await Task.yield()
        try await fifth.signOut()
        let readToTheEnd = await reading.value
        let order = lines(log).compactMap { $0["method"] as? String }
        let lastList = order.lastIndex(of: "model/list") ?? -1, signedOutAt = order.lastIndex(of: "account/logout") ?? -1
        check(!readToTheEnd && fifth.models == nil && fifth.snapshot().state == .signedOut && calls("model/list") == lists + 1
              && lastList < signedOutAt, "Sign Out during the list read stops the read: no further page is asked for after the sign-out")
        try await fifth.refreshAccount()
        check(fifth.snapshot().state == .signedOut, "and the connection is still there, signed out")
        fifth.shutdown()

        // The list's rules, as on Windows: what is left out, what is cleaned, and what makes the whole list unknown.
        try write(["account": "a"], to: auth)
        func row(_ id: Any, _ model: Any? = nil, name: String? = nil, standard: Bool = false, help: String = "") -> [String: Any] {
            var value: [String: Any] = ["id": id, "hidden": false, "isDefault": standard, "description": help]
            if let model { value["model"] = model }
            if let name { value["displayName"] = name }
            return value
        }
        try control(["models": [row("list-a", "list-a", name: " List\u{07} A\n", standard: true, help: String(repeating: "d", count: 3000)),
                                row("gpt-reserve", "gpt-reserve", name: "Reserve"), row("list-b", "gpt-reserve", name: "Reserve by its model"),
                                row("list-a", "list-a-again", name: "Repeated"), row("list-c", "  ", name: ""), row("list-d", name: "List D")]])
        AIModelPreference.chosen = ("list-c", "An older name")
        let sixth = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        try await sixth.refreshAccount()
        let rulesRead = await sixth.refreshModels()
        let cleaned = sixth.models ?? []
        check(rulesRead && cleaned.map(\.id) == ["list-a", "list-c", "list-d"] && cleaned.map(\.name) == ["List A", "list-c", "List D"]
              && cleaned.map(\.slug) == ["list-a", "list-c", "list-d"] && cleaned.first?.help.count == 2048 && cleaned.first?.help.hasSuffix("…") == true,
              "the list leaves out the reserved model and a repeated id, and cleans names (one line, 120 characters) and descriptions (2,048)")
        check(AIModelPreference.chosen?.id == "list-c" && AIModelPreference.chosen?.name == "list-c" && sixth.modelNotice == nil,
              "the saved name follows the list's name for the saved model")
        UserDefaults.standard.set("gpt-reserve", forKey: AIModelPreference.idKey)
        let reserved = AIModelPreference.chosen
        UserDefaults.standard.set(String(repeating: "i", count: 257), forKey: AIModelPreference.idKey)
        let tooLong = AIModelPreference.chosen
        check(reserved == nil && tooLong == nil, "a saved choice of the reserved model, or of an id the app would never send, counts as no choice")
        AIModelPreference.chosen = ("list-zzz", "Not Listed")
        let untrusted: [(String, [String: Any], Int)] = [
            ("a row with no id", ["models": [row("list-a"), row("")]], 1),
            ("an id that is not text", ["models": [row(7)]], 1),
            ("a row that is not an object", ["models": [row("list-a"), "list-b"] as [Any]], 1),
            ("an id over 256 characters", ["models": [row(String(repeating: "i", count: 257))]], 1),
            ("a control character in a model's own name", ["models": [row("list-a", "list\u{07}a")]], 1),
            ("no rows", ["models": "none"], 1),
            ("a cursor that repeats", ["modelList": "repeatCursor"], 2),
            ("a cursor that is not text", ["modelList": "numberCursor"], 1),
            ("more than 100 pages", ["modelList": "endless"], 101),
        ]
        for (what, value, pages) in untrusted {
            try control(value)
            lists = calls("model/list")
            let read = await sixth.refreshModels()
            check(!read && sixth.models == nil && AIModelPreference.chosen?.id == "list-zzz" && sixth.modelNotice == nil && calls("model/list") == lists + pages,
                  "the list is unknown with " + what + ": nothing is offered from it and the saved choice is kept")
        }
        AIModelPreference.chosen = nil

        // The allowance read is applied as it arrives: an update that follows it at once is merged onto it, not overwritten.
        try control(["rateLimits": ["limitId": "codex", "primary": ["usedPercent": 40, "windowDurationMins": 300, "resetsAt": soon],
                                    "secondary": ["usedPercent": 10, "windowDurationMins": 10080, "resetsAt": later]],
                     "rateLimitsAfterRead": ["limitId": "codex", "primary": ["usedPercent": 55]]])
        let inOrder = await sixth.refreshAllowance()
        check(inOrder && sixth.allowance?.primary == AIAllowanceWindow(usedPercent: 55, minutes: 300, resets: Date(timeIntervalSince1970: soon))
              && sixth.allowance?.secondary?.usedPercent == 10, "an update that follows the read at once is merged onto that read")
        // Values out of range, and values that are not numbers.
        try control(["rateLimits": ["limitId": "codex", "primary": ["usedPercent": 130, "windowDurationMins": 0, "resetsAt": 0],
                                    "secondary": ["usedPercent": "12", "windowDurationMins": 10080, "resetsAt": later]]])
        _ = await sixth.refreshAllowance()
        check(sixth.allowance?.primary == AIAllowanceWindow(usedPercent: 100, minutes: nil, resets: nil) && sixth.allowance?.secondary?.usedPercent == nil
              && sixth.allowance?.windows.map(\.slot) == ["primary"],
              "a percentage is kept from 0 to 100; a length or reset time out of range is unknown; a window whose percentage is not a number is not shown")
        try control(["rateLimitsUpdate": ["limitId": "codex", "primary": NSNull(), "secondary": ["usedPercent": 20, "windowDurationMins": NSNull()]]])
        _ = try await sixth.converse(context: "", messages: [["role": "user", "text": "LIMITS_UPDATE with nulls"]], recipient: sixth.recipient)
        check(sixth.allowance?.secondary == AIAllowanceWindow(usedPercent: 20, minutes: nil, resets: Date(timeIntervalSince1970: later))
              && sixth.allowance?.primary?.usedPercent == 100,
              "in an update a value left out keeps what was known, a value given as null becomes unknown, and a window given as null is kept")
        sixth.shutdown()

        // Before any read the limit is ChatGPT's main one, and an update never changes which limit this is.
        let seventh = ChatGPTTutor(executable: mockServer, storage: home, resources: resources)
        try await seventh.refreshAccount()
        func askSeventh(_ question: String, reported: (@MainActor (String) -> Void)? = nil) async -> Error? {
            do { _ = try await seventh.converse(context: "", messages: [["role": "user", "text": question]], recipient: seventh.recipient, modelReported: reported); return nil }
            catch { return error }
        }
        try control(["rateLimitsUpdate": ["primary": ["usedPercent": 30, "windowDurationMins": 300]]])
        _ = await askSeventh("LIMITS_UPDATE before a read")
        try control(["rateLimitsUpdate": ["limitId": "codex", "primary": ["usedPercent": 31]]])
        _ = await askSeventh("LIMITS_UPDATE named")
        try control(["rateLimitsUpdate": ["limitId": "codex_other", "primary": ["usedPercent": 99]]])
        _ = await askSeventh("LIMITS_UPDATE another limit")
        check(seventh.allowance?.primary == AIAllowanceWindow(usedPercent: 31, minutes: 300, resets: nil) && seventh.allowance?.limitID == "codex",
              "before any read, updates with no limit named or for the main limit are merged, and one for another limit is not")

        // The two further kinds told as busy, and words alone, through a question.
        try control([:])
        reads = calls("account/rateLimits/read")
        let capacity = await askSeventh("FAIL_CAPACITY"), attempts = await askSeventh("FAIL_ATTEMPTS_429")
        let serverAttempts = await askSeventh("FAIL_ATTEMPTS_500"), wordsOnly = await askSeventh("FAIL_WORDS")
        check((capacity as? ChatGPTTutor.Failure)?.message == "ChatGPT is busy. Try again in a moment." && (attempts as? ChatGPTTutor.Failure)?.kind == .busy
              && (serverAttempts as? ChatGPTTutor.Failure)?.message == ChatGPTTutor.couldNotComplete
              && (wordsOnly as? ChatGPTTutor.Failure)?.message == ChatGPTTutor.couldNotComplete && (wordsOnly as? ChatGPTTutor.Failure)?.kind == nil
              && calls("account/rateLimits/read") == reads,
              "no capacity and an outlasted rate limit are told as busy; a failure that only mentions usage, a limit, 429 or a quota is told as any other; none reads the allowance")

        // The user chose another model while the question was out: the sentence names the model that failed and clears nothing.
        _ = await seventh.refreshModels()
        AIModelPreference.chosen = ("fixture-small-id", "Fixture Small")
        try control(["withdrawn": ["fixture-small"]])
        let notOffered = await askSeventh("QUESTION_THEN_ANOTHER_CHOICE", reported: { _ in AIModelPreference.chosen = ("fixture-mini", "Fixture Mini") })
        check((notOffered as? ChatGPTTutor.Failure)?.message == "ChatGPT no longer offers Fixture Small. Choose Send again."
              && AIModelPreference.chosen?.id == "fixture-mini" && seventh.models?.count == 3 && seventh.modelNotice == nil
              && notOffered.map { AIConnectionText.failure($0, questionBack: true) } == "ChatGPT no longer offers Fixture Small. Choose Send again.",
              "a model withdrawn after the user chose another: the newer choice, the list and AI Options are left alone")
        try control([:])
        AIModelPreference.chosen = nil

        // Sign Out has begun: a question asked now is not sent as the account that is leaving.
        let starts = calls("thread/start")
        let leaving = Task { @MainActor in try? await seventh.signOut() }
        await Task.yield()
        let refused = await askSeventh("QUESTION_WHILE_SIGNING_OUT")
        _ = await leaving.value
        check(refused != nil && calls("thread/start") == starts && seventh.snapshot().state == .signedOut,
              "a question asked while Sign Out is under way is not sent")
        seventh.shutdown()
        check(changes > 0, "the panes and AI Options are told when the list or the allowance changes")
        try await reasoningEffort(mockServer, work.appendingPathComponent("effort/server"), resources)
        print("PASS: model choice and allowance protocol checks completed"); fflush(stdout)
    }

    @MainActor static func reasoningEffort(_ mock: URL, _ home: URL, _ resources: URL) async throws {
        try FileManager.default.createDirectory(at: home, withIntermediateDirectories: true)
        let log = home.appendingPathComponent("requests.jsonl")
        func calls(_ method: String) -> [[String: Any]] {
            lines(log).filter { $0["method"] as? String == method }.compactMap { $0["params"] as? [String: Any] }
        }
        func control(_ value: [String: Any]) throws { try write(value, to: home.appendingPathComponent("control.json")) }
        func account(_ name: String) throws { try write(["account": name], to: home.appendingPathComponent("auth.json")) }
        func makeTutor() -> ChatGPTTutor { ChatGPTTutor(executable: mock, storage: home, resources: resources) }
        func ask(_ tutor: ChatGPTTutor, _ purpose: ChatGPTTutor.Purpose = .learning) async throws -> String? {
            _ = try await tutor.converse(context: "", messages: [["role": "user", "text": "EFFORT_TEST"]], purpose: purpose)
            return calls("turn/start").last?["effort"] as? String
        }
        AIModelPreference.chosen = nil; AIReasoningChoice.saved = nil
        defer { AIModelPreference.chosen = nil; AIReasoningChoice.saved = nil }
        try account("a")
        let first = makeTutor()
        try await first.refreshAccount()
        _ = await first.refreshModels()
        check(first.effortModel?.id == "fixture-model" && first.effortModel?.defaultEffortTitle == "Model default (Medium)",
              "effort follows the entry marked isDefault when there is no explicit model")
        check(try await ask(first) == nil, "following the recommendation sends no effort")
        first.chooseEffort("ultra"); first.chooseEffort("persistent")
        check(try await ask(first) == nil && AIReasoningChoice.saved == nil, "Ultra and Persistent cannot be offered, saved or sent as single-assistant levels")
        first.chooseEffort("xhigh")
        let stored = UserDefaults.standard.dictionary(forKey: AIReasoningChoice.key) as? [String: String]
        check(stored == ["recipient": first.recipient!, "model": "fixture-model", "effort": "xhigh"]
              && !String(describing: stored).contains("synthetic") && !String(describing: stored).contains("@"),
              "the saved setting contains only an opaque recipient, the model id and the effort")
        for purpose in [ChatGPTTutor.Purpose.learning, .script, .report, .worksheet] {
            let level = try await ask(first, purpose)
            check(level == "xhigh" && calls("thread/start").last?["model"] == nil && calls("thread/start").last?["effort"] == nil,
                  "\(purpose) passes the explicit effort on the turn without pinning the provider's default model")
        }
        first.shutdown()

        // A second process opens the same synthetic profile and sends its first question without opening AI Options.
        UserDefaults.standard.synchronize()
        let prior = calls("model/list").count, turns = calls("turn/start").count
        let process = Process()
        process.executableURL = URL(fileURLWithPath: CommandLine.arguments[0])
        process.arguments = [mock.path, home.path, resources.path, "--restore-effort"]
        try process.run(); process.waitUntilExit()
        check(process.terminationStatus == 0 && calls("turn/start").count == turns + 1 && calls("model/list").count == prior + 2
              && calls("turn/start").last?["effort"] as? String == "xhigh",
              "after a real restart a saved effort alone triggers both list pages before the first turn")

        let tutor = makeTutor()
        defer { tutor.shutdown() }
        try control(["modelList": "error"])
        check(try await ask(tutor) == nil && tutor.models == nil && AIReasoningChoice.saved != nil,
              "a failed first catalogue read suppresses a saved effort without losing it")
        try control([:]); _ = await tutor.refreshModels()
        check(try await ask(tutor) == "xhigh", "after verification the choice works again for the same account and model")
        try control(["threadModel": "other-model"])
        check(try await ask(tutor) == nil, "the model that actually started differs from the default, so no override goes")
        try control(["threadModel": NSNull()])
        check(try await ask(tutor) == nil, "an unnamed answering model never gets a saved override")
        try control([:])
        tutor.chooseModel(("fixture-small-id", "Fixture Small"))
        check(AIReasoningChoice.saved == nil && tutor.selectedEffort == nil, "changing model discards the previous override")
        tutor.chooseEffort("xhigh")
        check(try await ask(tutor) == nil, "a level not offered by this model cannot be chosen")
        tutor.chooseEffort("high")
        let explicit = try await ask(tutor)
        check(explicit == "high" && calls("thread/start").last?["model"] as? String == "fixture-small",
              "the saved preference uses the model id and checks the wire name returned by the provider")
        try control(["threadModel": "fixture-small-id"])
        check(try await ask(tutor) == nil, "an id in place of a distinct wire name cannot prove the model matched")
        // Hold the first model page until a question is preparing for the same account, then hold a thread while
        // the choice changes. The first question joins one catalogue read. The next cannot carry a stale level.
        func waitFor(_ method: String, after count: Int) async throws {
            let end = Date().addingTimeInterval(4)
            while calls(method).count <= count {
                if Date() >= end { throw ChatGPTTutor.Failure(message: "Expected a fresh " + method) }
                try await Task.sleep(nanoseconds: 10_000_000)
            }
        }
        try control([:])
        let modelsBefore = calls("model/list").count, accountsBefore = calls("account/read").count
        let modelGate = home.appendingPathComponent("hold-model-list")
        try Data().write(to: modelGate)
        let reading = Task { @MainActor in await tutor.refreshModels() }
        try await waitFor("model/list", after: modelsBefore)
        let sending = Task { @MainActor in try await ask(tutor) }
        try await waitFor("account/read", after: accountsBefore)
        try FileManager.default.removeItem(at: modelGate)
        let complete = await reading.value, level = try await sending.value
        check(complete && level == "high" && calls("model/list").count == modelsBefore + 2,
              "a question during the two-page check uses one verified list and the correct effort")
        let threadsBefore = calls("thread/start").count, threadGate = home.appendingPathComponent("hold-thread-start")
        try Data().write(to: threadGate)
        let prepared = Task { @MainActor in try await ask(tutor) }
        try await waitFor("thread/start", after: threadsBefore)
        tutor.chooseEffort("low")
        try FileManager.default.removeItem(at: threadGate)
        check(try await prepared.value == "high", "an effort change after thread creation preserves the prepared question's level")
        check(try await ask(tutor) == "low", "the next question uses the newly chosen effort")
        tutor.chooseEffort("high")
        // An outage is not a switch. Another workspace using the same email is.
        try control(["accountRead": "offline"]); try? await tutor.refreshAccount()
        try control([:])
        check(try await ask(tutor) == "high", "Retry as the same recipient revalidates the saved level")
        try account("a2")
        check(try await ask(tutor) == nil && AIReasoningChoice.saved == nil, "same email and a different workspace clears the effort")
        try account("a")
        check(try await ask(tutor) == nil, "switching back cannot resurrect the earlier effort")
        tutor.chooseEffort("low")
        try await tutor.signOut()
        check(AIReasoningChoice.saved == nil, "Sign Out clears the explicit effort")
        try account("w1"); try await tutor.refreshAccount(); _ = await tutor.refreshModels()
        tutor.chooseEffort("high")
        check(try await ask(tutor) == "high" && AIReasoningChoice.saved == nil, "an incomplete identity can choose an effort only for the current connection")
        try account("w2")
        check(try await ask(tutor) == nil, "a partial identity change retires the session choice")

        try account("a"); try await tutor.refreshAccount()
        tutor.chooseModel(nil)
        func model(_ levels: [String], _ recommended: String, _ marked: Bool = true) -> [String: Any] {
            ["id": "fixture-model", "model": "fixture-model", "isDefault": marked, "defaultReasoningEffort": recommended,
             "supportedReasoningEfforts": levels.map { ["reasoningEffort": $0] }]
        }
        func catalogue(_ entries: [[String: Any]]) async throws {
            try control(["models": entries])
            guard await tutor.refreshModels() else { throw ChatGPTTutor.Failure(message: "Effort catalogue could not be read") }
        }
        let low = model(["low", "high"], "low")
        try await catalogue([low])
        tutor.chooseEffort("low")
        try await catalogue([model(["low","high"], "high")])
        let pinned = try await ask(tutor)
        check(tutor.effortModel?.defaultEffortTitle == "Model default (High)" && pinned == "low",
              "an explicit pin holds when the same model changes its recommendation")
        tutor.chooseEffort(nil); try await catalogue([low])
        check(try await ask(tutor) == nil && tutor.effortModel?.defaultEffortTitle == "Model default (Low)",
              "Model default follows a later recommendation without sending an effort")
        tutor.chooseEffort("high")
        try await catalogue([model(["low","medium"], "medium")])
        check(try await ask(tutor) == nil && AIReasoningChoice.saved == nil, "a level removed from the catalogue is forgotten")
        tutor.chooseEffort("medium")
        var other = model(["low", "medium"], "low")
        other["id"] = "other-model"; other["model"] = "other-model"
        try await catalogue([model(["low", "medium"], "medium", false), other])
        check(tutor.effortModel?.id == "other-model" && AIReasoningChoice.saved == nil,
              "a different provider default, even one supporting the old level, starts with its own recommendation")
        try await catalogue([model(["low","high"], "unknown")])
        check(tutor.effortModel?.defaultEffortTitle == "Model default", "a missing or unlisted recommendation is never invented")
        try await catalogue([model(["", " high", "low", "low", "high\n"], "low")])
        check(tutor.effortModel?.efforts.map(\.id) == ["low"], "blank, duplicate and malformed entries do not create extra choices")
        try await catalogue([model(["low", "high"], "low", false)])
        check(tutor.effortModel == nil, "without an isDefault model StatsDirect does not guess")
        try await catalogue([low, ["id": "second", "isDefault": true]])
        check(tutor.effortModel == nil, "two defaults cannot select an effort catalogue")
        try await catalogue([["id": "fixture-model", "isDefault": true]])
        check(tutor.effortModel?.efforts.isEmpty == true, "an older catalogue without effort metadata still supplies a valid model")
        var unnamed = low
        unnamed.removeValue(forKey: "model")
        try await catalogue([unnamed])
        check(tutor.effortModel?.efforts.isEmpty == true, "no override can be chosen when a model lacks a verifiable wire name")
        try control([:]); _ = await tutor.refreshModels()
        tutor.chooseModel(("fixture-small-id", "Fixture Small")); tutor.chooseEffort("high")
        try control(["withdrawn": ["fixture-small"]])
        do { _ = try await ask(tutor); check(false, "the withdrawn model was accepted") }
        catch let failure as ChatGPTTutor.Failure {
            check(failure.kind == .modelWithdrawn && AIReasoningChoice.saved == nil, "a withdrawn model loses its effort override")
        }
        try control([:]); _ = await tutor.refreshModels(); tutor.chooseEffort("high")
        try control(["accountRead": "refused"]); try await tutor.refreshAccount()
        check(AIReasoningChoice.saved == nil && tutor.signInEnded, "a revoked sign-in also removes the effort")
    }
}
