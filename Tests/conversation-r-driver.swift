import Foundation

@main struct ConversationRTests {
    static var checks = 0
    static func check(_ ok: Bool,_ message: String) throws {
        guard ok else { throw ConversationRScript.Failure(message:message) }; checks += 1; print("PASS: " + message)
    }
    static func runR(_ code: String,_ name: String,_ assertions: String) throws {
        let folder=URL(fileURLWithPath:CommandLine.arguments[1]).appendingPathComponent(name)
        try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:true)
        let file=folder.appendingPathComponent("check.R"), log=folder.appendingPathComponent("output.txt")
        try (code + "\n" + assertions + "\ncat('STATSDIRECT_R_PASS\\n')\n").write(to:file,atomically:true,encoding:.utf8)
        FileManager.default.createFile(atPath:log.path,contents:nil)
        let handle=try FileHandle(forWritingTo:log); defer { try? handle.close() }
        let process=Process(); process.executableURL=URL(fileURLWithPath:CommandLine.arguments[2]); process.arguments=["--vanilla",file.path]
        process.currentDirectoryURL=folder; process.standardOutput=handle; process.standardError=handle
        try process.run(); process.waitUntilExit()
        let output=try String(contentsOf:log,encoding:.utf8)
        try check(process.terminationStatus==0 && output.contains("STATSDIRECT_R_PASS"),"real R executes \(name): " + (process.terminationStatus==0 ? "validated" : output))
    }
    static func main() {
        do { try run() } catch { print("FAIL: " + error.localizedDescription); exit(1) }
    }
    static func run() throws {
        let source="before <- c(312,242,340,388,296,254,391,402,290)\nafter <- c(300,201,232,312,220,256,328,330,231)"
        let example=try String(contentsOfFile:"Tests/ai-pefr.R",encoding:.utf8)
        let reply="Use the paired data.\n```r\nd <- before - after\n```\nThen analyse:\n```r\n" + example + "\n```"
        var messages=[["role":"user","text":"Explain pairing","rSource":source],["role":"assistant","text":reply]]
        let full=try ConversationRScript.build(messages,messageIndex:1)
        try runR(full,"pefr-full","stopifnot(length(d)==9, abs(unname(t.test(before,after,paired=TRUE)$statistic)-4.9257744860354)<1e-12, file.exists('Rplots.pdf'))")
        try check(full.contains("Nothing has been run automatically") && full.contains("running this script runs all included code"),"export labels source replay for review")
        let first=try ConversationRScript.build(messages,messageIndex:1,blockIndex:0)
        try runR(first,"first-block","stopifnot(length(d)==9, !exists('nonzero'), !file.exists('Rplots.pdf'))")
        messages.append(["role":"user","text":"Continue without sharing"])
        messages.append(["role":"assistant","text":"```r\nstopifnot(length(d)==9)\nprint(mean(d))\n```"])
        try runR(ConversationRScript.build(messages,messageIndex:3),"followup","stopifnot(length(before)==9)")
        messages.append(["role":"user","text":"Changed source","rSource":"before <- 999\nafter <- 1" ])
        messages.append(["role":"assistant","text":"```r\nlater_only <- TRUE\n```"])
        try check(try ConversationRScript.build(messages,messageIndex:1)==full,"older replies exclude later source edits and R code")
        let fresh=try ConversationRScript.build([["role":"assistant","text":"```r\nx <- 1\n```"]],messageIndex:0)
        try check(!fresh.contains("before <-") && !fresh.contains(".statsdirect_data"),"new conversations do not inherit old data")
        // Copy (Windows 5.4.10): code that reads worksheet values takes the fixed values with it, so that it runs wherever it is pasted.
        let macKey="6F9619FF-8B86-D011-B42D-00C04FC964FF", windowsKey="0123456789abcdef0123456789abcdef"
        func snapshot(_ key: String,_ values: [Int]) throws -> String { try ConversationRScript.dataset(["datasetId":key,"columns":[["index":0,"values":values]]]) }
        let macData=try snapshot(macKey,[7,8]), windowsData=try snapshot(windowsKey,[5,6,9])
        let heading="# Worksheet values read for this code (fixed snapshot)\n"
        let readsMac="x <- .statsdirect_data[['" + macKey + "']]$column_0"
        let readsWindows="y <- .statsdirect_data [[ \"" + windowsKey + "\" ] ]$column_0"
        let withData=[["role":"user","text":"Compare"],["role":"assistant","rData":macData,"text":"```r\n" + readsMac + "\n```"]]
        let copied=ConversationRScript.forClipboard(withData,messageIndex:1,code:readsMac)
        try check(copied==heading + macData + "\n" + readsMac,"Copy puts the fixed worksheet values that the code reads before the code")
        try runR(copied,"copied-snapshot","stopifnot(identical(x, c(7, 8)))")
        try check(ConversationRScript.forClipboard(withData,messageIndex:1,code:"d <- before - after")=="d <- before - after",
                  "Copy leaves code that reads no worksheet values as it is")
        try check(ConversationRScript.forClipboard(withData,messageIndex:1,code:"# x <- .statsdirect_data[[1]]\ny <- 1")=="# x <- .statsdirect_data[[1]]\ny <- 1"
                  && ConversationRScript.forClipboard(withData,messageIndex:7,code:readsMac)==readsMac,
                  "a commented-out read takes no values, and a message that is not there gives the code alone")
        let two=[["role":"assistant","rData":macData,"text":"```r\n1\n```"],
                 ["role":"assistant","rData":windowsData + "\n" + macData,"text":"```r\n2\n```"]]
        let named=ConversationRScript.forClipboard(two,messageIndex:1,code:readsWindows)
        try check(named==heading + windowsData + "\n" + readsWindows && !named.contains(macKey),"Copy takes only the worksheet values that the code names")
        try runR(named,"copied-named-snapshot","stopifnot(identical(y, c(5, 6, 9)), length(.statsdirect_data) == 1L)")
        for lookup in ["x <- .statsdirect_data[[1]]", "x <- get(\".statsdirect_data\")[[1]]", readsMac + "\nz <- .statsdirect_data$other"] {
            let whole=ConversationRScript.forClipboard(two,messageIndex:1,code:lookup)
            try check(whole==heading + macData + windowsData + "\n" + lookup,
                      "code that reads the list another way takes every snapshot of the conversation, each once: " + lookup.prefix(34))
        }
        let unknown=ConversationRScript.forClipboard(two,messageIndex:1,code:"x <- .statsdirect_data[[\"ffffffffffffffffffffffffffffffff\"]]")
        try check(unknown=="x <- .statsdirect_data[[\"ffffffffffffffffffffffffffffffff\"]]","a key that no snapshot of the conversation defines brings no values")
        let later=[["role":"assistant","rData":macData,"text":"```r\n1\n```"],["role":"user","text":"New","aiBoundary":"true"],
                   ["role":"assistant","rData":windowsData,"text":"```r\n2\n```"]]
        try check(ConversationRScript.forClipboard(later,messageIndex:2,code:"x <- .statsdirect_data[[1]]")==heading + windowsData + "\nx <- .statsdirect_data[[1]]",
                  "Copy takes no values from before the conversation's last boundary")
        let rows="# Check the rows. Rows 2 to 4 were read.\n"
        let commented=[["role":"assistant","rData":macData + rows + windowsData + "loose <- 1\n","text":"```r\n1\n```"]]
        let pieces=ConversationRScript.snapshots(commented[0]["rData"]!)
        try check(pieces.count==2 && pieces[0].id==macKey && pieces[0].code==macData && pieces[1].id==windowsKey && pieces[1].code==rows + windowsData + "loose <- 1\n",
                  "a reply's snapshots are read one by one, and the comment about the rows read stays with the snapshot after it")
        try check(ConversationRScript.snapshots("loose <- 1\n").map(\.id)==[nil] && ConversationRScript.snapshots(" \n").isEmpty
                  && ConversationRScript.forClipboard([["role":"assistant","rData":"loose <- 1\n"]],messageIndex:0,code:readsWindows)==heading + "loose <- 1\n\n" + readsWindows,
                  "a piece that does not show which snapshot it defines is kept")
        let references=ConversationRScript.referencedDatasets([readsMac,"plain <- 1",readsWindows])
        try check(references.usesData && references.ids==[macKey,windowsKey] && !ConversationRScript.referencedDatasets(["plain <- 1"]).usesData,
                  "the snapshots that code names are read from quoted keys in either platform's form")
        let user=try ConversationRScript.build([["role":"user","text":"```r\nx <- 5\n```"]],messageIndex:0)
        try runR(user,"user-code","stopifnot(x==5)")
        let mixed="```python\nprint('not R')\n```\n~~~~Rscript\nx <- 2\n~~~\nx <- 3\n~~~~\n```r\nunclosed"
        let blocks=ConversationRScript.blocks(mixed)
        try check(blocks.count==1 && blocks[0].code=="x <- 2\n~~~\nx <- 3","fence parser excludes other languages, shorter closers and unfinished blocks")
        let stepped=ConversationRScript.blocks("1. Take the differences:\n   ```r\n   d <- before - after\n     t.test(d)\n ok\n   ```\nDone.").map(\.code)
        try check(stepped==["d <- before - after\n  t.test(d)\n ok"],"a block fenced under a list item loses the fence's indent from each line that has it, and a shallower line stays as the page shows it")
        for info in ["r", "R", "Rscript", "r title=\"Description\"", "rscript\tcaption=\"Example\"", "  R\tmore metadata  "] {
            let tagged=ConversationRScript.blocks("```" + info + "\nvalue <- 17\n```")
            try check(tagged.map(\.code)==["value <- 17"],"the first language word identifies a completed R block: " + info)
        }
        for info in ["", "python", "{r}", "{r echo=FALSE}", "r-extra", "rscripted", "r\u{00a0}metadata", "r title=`invalid`"] {
            try check(ConversationRScript.blocks("```" + info + "\nignored <- TRUE\n```").isEmpty,
                      "non-R language labels and invalid backtick info are excluded: " + info)
        }
        let orderedReply = """
        ```r
        first_value <- 2
        ```
        ```python
        ignored <- TRUE
        ```
        ~~~~Rscript title="Second block"
        second_value <- first_value + 3
        ~~~~
           ```R\tcaption="Third block"
           third_value <- second_value * 2
           ```
        ```r unfinished
        never_complete <- TRUE
        """
        let ordered=ConversationRScript.blocks(orderedReply)
        try check(ordered.map(\.code)==["first_value <- 2", "second_value <- first_value + 3", "third_value <- second_value * 2"],
                  "mixed metadata, fence characters and list indentation retain the three completed R blocks in order")
        let otherCloser=ConversationRScript.blocks("~~~~r title=`example`\nvalue <- 1\n```\n~~~~")
        try check(otherCloser.map(\.code)==["value <- 1\n```"],"metadata does not permit a different fence character to end a block")
        // The shared examples of the Learning package: this reader and matcher must give what the reference gives.
        let examples=try JSONSerialization.jsonObject(with:Data(contentsOf:URL(fileURLWithPath:"Learn/Upstream/Learning/code-block-examples.json"))) as! [String:Any]
        let cases=examples["cases"] as! [[String:Any]], clicks=examples["matches"] as! [[String:Any]]
        func units(_ text: String) -> [UInt16] { Array(text.utf16) }
        var wrong: [String]=[]
        for item in cases {
            let expected=(item["blocks"] as! [[String:Any]]).map { ($0["r"] as! Bool,units($0["shown"] as! String),units($0["text"] as? String ?? $0["shown"] as! String)) }
            let read=ConversationRScript.readBlocks(item["markdown"] as! String).map { ($0.r,units($0.shown),units($0.text)) }
            if read.count != expected.count || zip(read,expected).contains(where:{ $0.0 != $1.0 || $0.1 != $1.1 || $0.2 != $1.2 }) { wrong.append(item["name"] as! String) }
        }
        try check(cases.count>=55 && wrong.isEmpty,"the reader returns the shared examples' blocks for all \(cases.count) replies" + (wrong.isEmpty ? "" : "; wrong: " + wrong.joined(separator:" | ")))
        wrong=[]
        for item in clicks {
            let reply=cases.first { $0["name"] as? String == item["case"] as? String }!["markdown"] as! String
            // "before" is what the page sends with an Open in R click from learning-v1.1.13: the code of the R blocks before it.
            let found=ConversationRScript.findBlock(ConversationRScript.readBlocks(reply),position:item["position"] as! Int,shown:item["shown"] as! String,
                                                    rOnly:item["rOnly"] as! Bool,before:item["before"] as? [String])
            if found != item["expect"] as! Int { wrong.append(item["name"] as! String) }
        }
        try check(clicks.count>=28 && clicks.contains { $0["before"] != nil } && wrong.isEmpty,
                  "a click is matched to a block as the shared examples say for all \(clicks.count) clicks" + (wrong.isEmpty ? "" : "; wrong: " + wrong.joined(separator:" | ")))
        // A reply that stopped: what this reader adds before the notice is what the shared examples say. The readers then
        // gain the block the reply ended inside, nothing else changes, and nothing more is left to close.
        let stopped=examples["stopped"] as! [[String:Any]]
        wrong=[]
        var closedBlocks=0, afterBreak=0
        for item in stopped {
            let reply=item["markdown"] as! String, closing=item["closing"] as! String
            let added=ConversationRScript.closingFence(reply)
            let before=ConversationRScript.readBlocks(reply), after=ConversationRScript.readBlocks(reply+added)
            let gained: Int=closing.isEmpty ? 0 : 1
            var same: Bool=after.count==before.count+gained
            for (old,new) in zip(before,after) {
                let shown: Bool=units(old.shown)==units(new.shown)
                let text: Bool=units(old.text)==units(new.text)
                if old.r != new.r || !shown || !text { same=false }
            }
            let nothingMore: Bool=ConversationRScript.closingFence(reply+added).isEmpty
            let exact: Bool=units(added)==units(closing)
            if !exact || !same || !nothingMore { wrong.append(item["name"] as! String) }
            if !closing.isEmpty { closedBlocks+=1 }
            if !closing.isEmpty && !closing.hasPrefix("\n") { afterBreak+=1 }
        }
        let stoppedNames: String=wrong.isEmpty ? "" : "; wrong: " + wrong.joined(separator:" | ")
        try check(stopped.count>=18 && closedBlocks>=12 && afterBreak>=3 && wrong.isEmpty,
                  "a reply that stopped has its open block closed as the shared examples say for all \(stopped.count) replies" + stoppedNames)
        try check(ConversationRScript.closingFence("").isEmpty && ConversationRScript.closingFence("Use:\n\n```r\nx <- 1\n```\n").isEmpty,
                  "an empty reply and a reply whose blocks are all closed have nothing added")
        let tabbed=ConversationRScript.readBlocks("```r\nf <- function(x) {\n\tx + 1\n}\n```")
        try check(tabbed.count==1 && tabbed[0].shown=="f <- function(x) {\n    x + 1\n}" && tabbed[0].text=="f <- function(x) {\n\tx + 1\n}"
                  && ConversationRScript.blocks("```r\nf <- function(x) {\n\tx + 1\n}\n```").map(\.code)==[tabbed[0].text],
                  "a Tab-indented line is matched as the page shows it, four spaces, and opened or copied with its tab")
        // A `before` must hold exactly the R blocks before the clicked one; zip alone would compare only the shorter list.
        let repeated=ConversationRScript.readBlocks("```r\nx <- c(1, 2, 3)\n```\n\n```r\nmean(x)\n```\n\n```r\nx <- c(4, 5, 6)\n```\n\n```r\nmean(x)\n```")
        let exact=ConversationRScript.findBlock(repeated,position:3,shown:"mean(x)",before:["x <- c(1, 2, 3)","mean(x)","x <- c(4, 5, 6)"])
        let tooFew=ConversationRScript.findBlock(repeated,position:3,shown:"mean(x)",before:["x <- c(1, 2, 3)","mean(x)"])
        let tooMany=ConversationRScript.findBlock(repeated,position:3,shown:"mean(x)",before:["x <- c(1, 2, 3)","mean(x)","x <- c(4, 5, 6)","mean(x)"])
        try check(exact==3 && tooFew == -1 && tooMany == -1,"a click whose `before` has fewer or more entries than R blocks before it matches no block")
        // Line breaks are found unit by unit, as the reference finds them, even when a combining mark follows one. Replies the
        // Learning page saves come back as Foundation-backed strings, which Foundation's own splitting also missed after LF.
        let accent="Two steps:\n\n```r\nx <- c(1, 2, 3)\n```\n\u{301} (a line that begins with a combining accent)\n\n```r\nmean(x)\n```"
        let carriage="```r\r\u{301}x <- 1\r```\r\n\u{301}y\r\n```r\r\ny <- 2\r\n```"
        let bridged=try JSONSerialization.jsonObject(with:JSONSerialization.data(withJSONObject:[accent,carriage])) as! [String]
        let expectedR=[["x <- c(1, 2, 3)","mean(x)"],["\u{301}x <- 1","y <- 2"],["x <- c(1, 2, 3)","mean(x)"],["\u{301}x <- 1","y <- 2"]]
        var marks: [String]=[]
        for (index,reply) in [accent,carriage,bridged[0],bridged[1]].enumerated() {
            let read=ConversationRScript.readBlocks(reply)
            let shown=read.filter(\.r).map { units($0.shown) }
            if read.count != 2 || shown != expectedR[index].map(units) { marks.append("reply \(index+1): "+read.map(\.shown).debugDescription) }
        }
        try check(marks.isEmpty,"a line break that a combining mark follows ends its line, in Swift and Foundation strings, as the reference reads it"
                  + (marks.isEmpty ? "" : "; read " + marks.joined(separator:" | ")))
        let replayMessages=[["role":"assistant","text":orderedReply]]
        let second=try ConversationRScript.build(replayMessages,messageIndex:0,blockIndex:1)
        try check(second.contains("first_value <- 2") && second.contains("second_value <- first_value + 3") && !second.contains("third_value <-"),
                  "selecting the metadata-bearing second block includes earlier R dependencies and excludes later blocks")
        try runR(ConversationRScript.build(replayMessages,messageIndex:0,blockIndex:2),"metadata-blocks",
                 "stopifnot(first_value==2, second_value==5, third_value==10, !exists('ignored'), !exists('never_complete'))")
        for index in [-2,9] { var rejected=false; do { _=try ConversationRScript.build(messages,messageIndex:1,blockIndex:index) } catch is ConversationRScript.Failure { rejected=true }; try check(rejected,"invalid block is rejected") }
        let special="quoted \"value\"\\path\nα\tline"
        let data:[String:Any]=["datasetId":"fixed-data","columns":[["index":7,"values":["1.5",NSNull(),"-2e1"]],["index":2,"values":[special,NSNull(),"x'); stop('INJECTED') #"]]]]
        let rData=try ConversationRScript.dataset(data)
        let worksheet=try ConversationRScript.build([["role":"assistant","rData":rData,"text":"```r\nnumbers <- .statsdirect_data[['fixed-data']][['column_7']]\nwords <- .statsdirect_data[['fixed-data']][['column_2']]\n```"]],messageIndex:0)
        try runR(worksheet,"worksheet","stopifnot(identical(numbers,c(1.5,NA,-20)), identical(words[1]," + (try ConversationRScript.quote(special)) + "), is.na(words[2]), length(words)==3)")
        try check(!rData.contains("column_0"),"worksheet aliases retain their actual column indices")
        // Reliability audit A4: a column the grid marks as holding text (rText) is character in the frozen binding, so text such
        // as 01, 1 and 001 stays three categories, as the worksheet's own route to R keeps it; a number column stays numeric.
        let categories:[String:Any]=["datasetId":"categories","columns":[["index":0,"rText":true,"values":["01","1",NSNull(),"001","A"]],["index":1,"values":["1","2","3","4","5"]]]]
        let categoryData=try ConversationRScript.dataset(categories)
        try runR(ConversationRScript.build([["role":"assistant","rData":categoryData,"text":"```r\ngroups <- table(.statsdirect_data[['categories']][['column_0']])\nvalues <- .statsdirect_data[['categories']][['column_1']]\nlabels <- .statsdirect_data[['categories']][['column_0']]\n```"]],messageIndex:0),
                 "text-categories","stopifnot(length(groups)==4, all(groups==1), setequal(names(groups),c('01','1','001','A')), is.character(labels), is.na(labels[3]), identical(values,c(1,2,3,4,5)))")
        var stripped=categories; ConversationRScript.removeLocalFields(&stripped)
        try check((stripped["columns"] as? [[String:Any]])?.allSatisfy({ $0["rText"] == nil }) == true && (stripped["columns"] as? [[String:Any]])?.count == 2,
                  "the binding's local type flag is removed before a read goes to a provider")
        let currentData=try ConversationRScript.dataset(["datasetId":"current-data","columns":[["index":0,"values":["3"]]]])
        let liveMessages=[
            ["role":"user","text":"```r\nstop('earlier user block')\n```","rSource":"stop('source snapshot')"],
            ["role":"assistant","rData":rData,"text":"```r\nstop('earlier assistant block')\n```"],
            ["role":"assistant","rData":"stop('incomplete binding')","text":"```r\nstop('incomplete reply')\n```","incomplete":"true"],
            ["role":"assistant","rData":currentData,"text":"```r\nfirst <- 1L\n```\n```r\nsecond <- .statsdirect_data[['fixed-data']][['column_7']][1L] + .statsdirect_data[['current-data']][['column_0']]\n```"],
            ["role":"assistant","rData":"stop('later data')","text":"```r\nstop('later assistant block')\n```"]
        ]
        try runR(ConversationRScript.executionCode(liveMessages,messageIndex:3,blockIndex:1), "live-single-block",
                 "stopifnot(second == 4.5, !exists('first'))")
        try runR(ConversationRScript.executionCode(liveMessages,messageIndex:3), "live-reply",
                 "stopifnot(first == 1L, second == 4.5)")
        let review=try ConversationRScript.build(liveMessages,messageIndex:3,currentReplyOnly:true)
        try check(review.contains("# Frozen worksheet data and R code from this reply.") && review.contains(currentData)
                  && !review.contains("earlier assistant block") && !review.contains(rData),
                  "worksheet review includes only the current reply's code and frozen data")
        let selfContainedMessages = [
            ["role":"assistant", "rData":rData, "text":"Earlier worksheet reply"],
            ["role":"assistant", "text":"```r\nexample_mean <- mean(c(2, 4, 6))\n```"]
        ]
        let selfContained = try ConversationRScript.build(selfContainedMessages, messageIndex: 1, currentReplyOnly: true)
        try check(selfContained.contains("# No frozen worksheet data was captured for this reply.")
                    && !selfContained.contains("# Frozen worksheet data and R code from this reply.") && !selfContained.contains(rData),
                  "worksheet review identifies when a self-contained reply has no worksheet data")
        try runR(selfContained, "worksheet-without-data", "stopifnot(example_mean == 4, !exists('.statsdirect_data'))")
        for index in [0,2] {
            var rejected=false
            do { _=try ConversationRScript.executionCode(liveMessages,messageIndex:index) }
            catch is ConversationRScript.Failure { rejected=true }
            try check(rejected,"live execution rejects learner code and incomplete assistant replies (row \(index))")
        }
        var rejected=false; do { _=try ConversationRScript.quote("null\0text") } catch is ConversationRScript.Failure { rejected=true }; try check(rejected,"R-incompatible null character is rejected")
        rejected=false; do { _=try ConversationRScript.build([["role":"assistant","rSource":String(repeating:"x",count:2_000_001),"text":"```r\nx\n```"]],messageIndex:0) } catch is ConversationRScript.Failure { rejected=true }; try check(rejected,"oversized replay is rejected")
        let long=String(repeating:"# full local source\n",count:1000) + source
        try runR(ConversationRScript.build([["role":"user","text":"Long source","rSource":long],["role":"assistant","text":"```r\nd <- before-after\n```"]],messageIndex:1),"full-local-source","stopifnot(length(d)==9)")
        try recipientBoundaries()
        print("PASS: \(checks) conversation R checks, including fifteen fresh real-R executions")
    }
    static func recipientBoundaries() throws {
        func fence(_ code:String) -> String { "```r\n" + code + "\n```" }
        let rows: [[String:String]] = [
            ["role":"user","rSource":"oldSource <- 40"],
            ["role":"assistant","rData":"oldFrozen <- 41","text":fence("oldExample <- 42")],
            ["role":"assistant","aiBoundary":"true","text":""],
            ["role":"user","rSource":"newSource <- 24"],
            ["role":"assistant","rData":"newFrozen <- 23","text":fence("newExample <- 22")],
            ["role":"assistant","text":fence("answer <- newFrozen + 1")]
        ]
        let script = try ConversationRScript.build(rows,messageIndex:5)
        try check(!script.contains("oldSource") && !script.contains("oldFrozen") && !script.contains("oldExample"),
                  "a provider change excludes the previous script, data and code from Open in R")
        try runR(script,"open-after-switch","stopifnot(newSource == 24, newExample == 22, answer == 24, !exists('oldFrozen'))")
        let current = try ConversationRScript.executionCode(rows,messageIndex:5)
        try check(current.contains("newFrozen") && !current.contains("oldFrozen"),"Run in this R session restores bindings for this recipient only")
        try runR(current,"run-after-switch","stopifnot(answer == 24, !exists('oldFrozen'), !exists('newSource'), !exists('newExample'))")
        let previous = try ConversationRScript.build(rows,messageIndex:1)
        try check(previous.contains("oldFrozen") && !previous.contains("newFrozen"),"reviewing an earlier reply still uses its own data")
        var learning = rows
        learning.remove(at:2)
        for i in learning.indices { learning[i]["recipient"] = i < 2 ? "first" : "second" }
        learning.insert(["role":"assistant","lessonPrompt":"true","text":"Study guide"], at:4)
        let restored = try ConversationRScript.build(learning,messageIndex:5)
        try check(!restored.contains("oldFrozen") && restored.contains("newSource") && restored.contains("newFrozen"),
                  "saved lesson replies respect the original recipient across a study guide")
        learning[5]["recipient"] = "first"
        let returning = try ConversationRScript.build(learning,messageIndex:5)
        try check(returning.contains("answer <- newFrozen + 1") && !returning.contains("oldFrozen <-") && !returning.contains("newFrozen <-"),
                  "switching back retains the selected code without restoring either earlier account's data")
    }
}
