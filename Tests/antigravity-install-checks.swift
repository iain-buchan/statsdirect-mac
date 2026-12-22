import Foundation

/// The set-up of Google's Antigravity CLI (Sources/AntigravityInstallation.swift), check for check as Windows has it
/// (tests/Learning/AntigravityInstallChecks.cs, 5.4.13), with the Mac's own for the packed download. Google's servers are a
/// stand-in in this process and Google's program is a few lines of text: nothing is downloaded and nothing of Google's is run.
private final class AntigravitySteps: @unchecked Sendable {
    private let lock = NSLock()
    private var seen: [AntigravitySetupProgress] = []
    func add(_ step: AntigravitySetupProgress) { lock.lock(); seen.append(step); lock.unlock() }
    var all: [AntigravitySetupProgress] { lock.lock(); defer { lock.unlock() }; return seen }
    /// Each step once, in the order in which it was first reported.
    var names: [String] { all.reduce(into: [String]()) { if $0.last != $1.step { $0.append($1.step) } } }
}

extension GeminiChecks {
    private typealias Answer = AntigravityStandIn.Answer

    private struct Place {
        let root: URL, program: URL
        /// What the set-up's own folder holds besides its lock, and what stands beside the program.
        var left: [String] { ((try? FileManager.default.contentsOfDirectory(atPath: root.path)) ?? []).filter { $0 != "install.lock" }.sorted() }
        var beside: [String] { ((try? FileManager.default.contentsOfDirectory(atPath: program.deletingLastPathComponent().path)) ?? []).sorted() }
        var installed: Data? { try? Data(contentsOf: program) }
    }

    private static func place(_ base: URL) -> Place {
        let folder = base.appendingPathComponent("install-" + UUID().uuidString)
        return Place(root: folder.appendingPathComponent("AntigravitySetup"), program: folder.appendingPathComponent("home/.local/bin/agy"))
    }

    private static func setUp(_ place: Place, idle: TimeInterval = 5, limit: TimeInterval = 30,
                              signer: @escaping @Sendable (URL) -> Bool = { _ in true }) -> AntigravityInstallation {
        AntigravityInstallation(root: place.root, program: place.program, idle: idle, limit: limit, signer: signer,
                                configuration: AntigravityStandIn.configuration)
    }

    /// "installed", "cancelled", or the sentence that the user would read.
    private static func outcome(_ setUp: AntigravityInstallation, steps: AntigravitySteps? = nil) async -> String {
        do {
            try await setUp.install { steps?.add($0) }
            return "installed"
        } catch is CancellationError { return "cancelled" }
        catch { return error.localizedDescription }
    }

    static func antigravityInstallChecks(_ base: URL) async throws {
        let fm = FileManager.default
        let list = AntigravityStandIn.list, payload = AntigravityStandIn.payload
        let program = Data("#!/bin/sh\necho stand-in for Google's program\n".utf8)
        let archive = try AntigravityStandIn.archive(program, in: base)
        let good: [String: Answer] = [list: AntigravityStandIn.release(archive), payload: Answer(body: archive)]

        let standard = GeminiConfiguration.standard
        let asks: String = standard.setup?.releaseList?.absoluteString ?? ""
        let puts: String = standard.setup?.program.path ?? ""
        let looks: String = standard.executable.path
        expect(asks == list && puts == looks && looks.hasSuffix("/.local/bin/agy"),
               "The set-up asks the release list that Google's own installer asks, and installs where StatsDirect looks for the program")

        var spot = place(base)
        try fm.createDirectory(at: spot.root.appendingPathComponent(".install-interrupted"), withIntermediateDirectories: true)
        try Data("HALF A DOWNLOAD".utf8).write(to: spot.root.appendingPathComponent(".install-interrupted/payload"))
        // The download comes in twenty pieces over half a second, so that the set-up can say how far it is.
        var slow = good
        slow[payload]?.pause = 0.025
        AntigravityStandIn.serve(slow)
        let steps = AntigravitySteps()
        var result = await outcome(setUp(spot), steps: steps)
        let mode = (try? fm.attributesOfItem(atPath: spot.program.path)[.posixPermissions] as? NSNumber)?.intValue ?? 0
        var placed: Bool = result == "installed" && spot.installed == program
        let runnable: Bool = mode & 0o111 == 0o111
        var tidy: Bool = spot.left.isEmpty && spot.beside == ["agy"]
        var asked: [String] = AntigravityStandIn.requests
        expect(placed && runnable && tidy && asked == [list, payload],
               "The set-up downloads the one file that Google's list names, unpacks the program, puts it where Google's installer does, and leaves nothing else behind, not even what an interrupted set-up left")
        let expected = ["Reading Google's release list…", "Downloading the Antigravity CLI from Google", "Verifying download…",
                        "Checking Google's signature…", "Installing the Antigravity CLI…", "Antigravity CLI ready"]
        let whole = Int64(archive.count)
        let far = steps.all.last { $0.step == expected[1] }
        let under: Bool = steps.all.contains { $0.step == expected[1] && $0.total == whole && ($0.received ?? 0) > 0 && ($0.received ?? whole) < whole }
        let told: Bool = steps.names == expected
        let whole1: Bool = far?.received == whole
        let whole2: Bool = far?.total == whole
        expect(told && under && whole1 && whole2,
               "The set-up window is told each step and how far the download is, while it comes")

        AntigravityStandIn.serve(good)
        result = await outcome(setUp(spot))
        expect(result == "installed" && spot.installed == program && AntigravityStandIn.requests.isEmpty,
               "A program that is already there is left alone, and Google is not asked")

        spot = place(base)
        AntigravityStandIn.serve(slow)
        let first = setUp(spot), second = setUp(spot)
        async let one = outcome(first), two = outcome(second)
        let both = await [one, two]
        placed = both == ["installed", "installed"] && spot.installed == program
        tidy = spot.left.isEmpty
        let downloads: Int = AntigravityStandIn.requests.filter { $0 == payload }.count
        expect(placed && tidy && downloads == 1,
               "Two set-ups at once download the program once")

        /// A set-up that must not install: its sentence, and that nothing of it is kept.
        func refusal(_ table: [String: Answer], idle: TimeInterval = 5, signer: @escaping @Sendable (URL) -> Bool = { _ in true }) async -> String {
            let spot = place(base)
            AntigravityStandIn.serve(table)
            let said = await outcome(setUp(spot, idle: idle, signer: signer))
            return spot.installed == nil && spot.left.isEmpty && !fm.fileExists(atPath: spot.program.path) ? said : "KEPT: " + said
        }

        var table = good
        table[list] = AntigravityStandIn.release(archive, sha512: String(repeating: "0", count: 128))
        expect(await refusal(table) == AntigravitySetupText.wrongChecksum, "A download that does not match the checksum in Google's list is not installed")
        expect(await refusal(good, signer: { _ in false }) == AntigravitySetupText.notSigned,
               "A download with the right checksum is not installed unless Google signed it")
        spot = place(base)
        AntigravityStandIn.serve(good)
        let own = AntigravityInstallation(root: spot.root, program: spot.program, configuration: AntigravityStandIn.configuration)
        result = await outcome(own)
        expect(result == AntigravitySetupText.notSigned && spot.installed == nil && spot.left.isEmpty,
               "StatsDirect's own check of the signature is the one in use, and it refuses a file that nobody signed")

        expect(await refusal([:]) == AntigravitySetupText.unreachable && AntigravityStandIn.requests == [list],
               "Without Google's release list nothing is downloaded")
        table = good
        table[list]?.status = 404
        expect(await refusal(table) == AntigravitySetupText.unreachable && AntigravityStandIn.requests == [list],
               "A release list that Google does not hand over is not acted on")
        table[list] = Answer(location: "https://example.com/manifests/darwin_arm64.json")
        table["https://example.com/manifests/darwin_arm64.json"] = AntigravityStandIn.release(archive)
        expect(await refusal(table) == AntigravitySetupText.unreachable && AntigravityStandIn.requests == [list],
               "A release list that is sent on to another address is not followed")
        table = good
        table[list] = Answer(body: Data("<html>Sign in to the network</html>".utf8))
        expect(await refusal(table) == AntigravitySetupText.unexpected, "A release list that is not Google's list is not acted on")
        table[list] = Answer(body: Data(repeating: 0x20, count: AntigravityInstallation.largestList + 1))
        expect(await refusal(table) == AntigravitySetupText.unexpected, "A release list beyond any size that Google's has is not read")
        for elsewhere in ["https://example.com/cli_mac_arm64.tar.gz", "http://storage.googleapis.com/antigravity-public/cli_mac_arm64.tar.gz"] {
            table = [list: AntigravityStandIn.release(archive, url: elsewhere), elsewhere: Answer(body: archive)]
            // Short typed statements: the hosted runner's Swift 6.1 gives up on this check written as one expression.
            let outcome: String = await refusal(table)
            let asked: [String] = AntigravityStandIn.requests
            let scheme: String = URL(string: elsewhere)?.scheme ?? ""
            let host: String = URL(string: elsewhere)?.host ?? ""
            let refused: Bool = outcome == AntigravitySetupText.unexpected
            let listOnly: Bool = asked == [list]
            let named: String = "A release list that names a download at " + scheme + "://" + host + " is not acted on"
            expect(refused && listOnly, named)
        }

        table = good
        table[payload]?.status = 404
        expect(await refusal(table) == AntigravitySetupText.notDownloaded, "A program that Google does not hand over is not installed")
        let other = "https://dl.google.com/antigravity/cli_mac_arm64.tar.gz"
        spot = place(base)
        AntigravityStandIn.serve([list: good[list]!, payload: Answer(location: other), other: Answer(body: archive)])
        result = await outcome(setUp(spot))
        placed = result == "installed" && spot.installed == program
        asked = AntigravityStandIn.requests
        expect(placed && asked == [list, payload, other],
               "A download that Google sends on to another of its own addresses is followed")
        let foreign = "https://example.com/cli_mac_arm64.tar.gz"
        table = [list: good[list]!, payload: Answer(location: foreign), foreign: Answer(body: archive)]
        expect(await refusal(table) == AntigravitySetupText.unexpected && !AntigravityStandIn.requests.contains(foreign),
               "A download that is sent on to an address that is not Google's is not followed")
        table = [list: good[list]!, payload: Answer(location: other), other: Answer(location: payload)]
        expect(await refusal(table) == AntigravitySetupText.notDownloaded && AntigravityStandIn.requests.count <= 8,
               "A download that is sent on without end is given up")
        table = good
        table[payload]?.declared = Int64(archive.count) + 100
        expect(await refusal(table) == AntigravitySetupText.notDownloaded, "A download that ends early is not installed")
        table[payload]?.declared = AntigravityInstallation.largestProgram + 1
        expect(await refusal(table) == AntigravitySetupText.unexpected, "A program beyond any size that Google's has is not downloaded")
        table = good
        table[payload]?.stalls = true
        expect(await refusal(table, idle: 1) == AntigravitySetupText.stalled, "A download that stops coming is given up, and nothing of it is kept")

        spot = place(base)
        slow[payload]?.pause = 0.5
        AntigravityStandIn.serve(slow)
        let stopped = setUp(spot)
        let running = Task { await outcome(stopped) }
        let until = ProcessInfo.processInfo.systemUptime + 10
        while !AntigravityStandIn.requests.contains(payload), ProcessInfo.processInfo.systemUptime < until {
            try await Task.sleep(nanoseconds: 20_000_000)
        }
        try await Task.sleep(nanoseconds: 300_000_000)
        running.cancel()
        result = await running.value
        expect(result == "cancelled" && spot.installed == nil && spot.left.isEmpty, "Cancel stops the download, and nothing of it is kept")

        AntigravityStandIn.serve(slow)
        let late = place(base)
        result = await outcome(setUp(late, limit: 1))
        expect(result == AntigravitySetupText.tooLong && late.installed == nil && late.left.isEmpty,
               "A set-up that takes longer than its limit is given up, and nothing of it is kept")

        let intel = AntigravityInstallation(root: spot.root, program: spot.program, platform: "darwin_amd64")
        expect(intel.releaseList?.absoluteString == list.replacingOccurrences(of: "darwin_arm64", with: "darwin_amd64"),
               "On an Intel Mac the set-up would ask for Google's Intel program, as Google's installer does")
        let none = place(base)
        AntigravityStandIn.serve(good)
        let unknown = AntigravityInstallation(root: none.root, program: none.program, platform: "darwin_riscv", signer: { _ in true },
                                              configuration: AntigravityStandIn.configuration)
        result = await outcome(unknown)
        expect(result == AntigravitySetupText.unexpected && AntigravityStandIn.requests.isEmpty && none.installed == nil,
               "Where Google offers no program, Google is not asked")

        let googles = ["https://storage.googleapis.com/a", "https://antigravity-public.storage.googleapis.com/a", "https://dl.google.com/a",
                       "https://antigravity.google/a", "https://edgedl.me.gvt1.com/a", "https://" + AntigravityInstallation.releaseHost + "/a",
                       "https://storage.googleapis.com:443/a"]
        let others = ["http://storage.googleapis.com/a", "https://storage.googleapis.com.example.com/a", "https://examplestorage.googleapis.com.evil.test/a",
                      "https://user@storage.googleapis.com/a", "https://user:word@dl.google.com/a", "https://storage.googleapis.com:8443/a",
                      "https://google.com/a", "https://gvt1.com/a", "https://antigravity.google.example/a", "file:///tmp/a", "https:///a"]
        let allGoogles: Bool = googles.allSatisfy { AntigravityInstallation.googlesAddress(URL(string: $0)) }
        let noOthers: Bool = !others.contains { AntigravityInstallation.googlesAddress(URL(string: $0)) }
        expect(allGoogles && noOthers && !AntigravityInstallation.googlesAddress(nil), "Only Google's own addresses over HTTPS count as Google's")

        // The Mac's own: Google packs the Mac's program, and the program goes into a folder of the user's home folder.
        let linked = try AntigravityStandIn.archive(Data(), in: base, link: "/bin/sh")
        table = [list: AntigravityStandIn.release(linked), payload: Answer(body: linked)]
        expect(await refusal(table) == AntigravitySetupText.notUnpacked, "A download whose program is a link to something else is not installed")
        let empty = try AntigravityStandIn.archive(program, in: base, member: "something-else")
        table = [list: AntigravityStandIn.release(empty), payload: Answer(body: empty)]
        expect(await refusal(table) == AntigravitySetupText.notUnpacked, "A download without Google's program in it is not installed")
        let raw = Data("not an archive".utf8)
        table = [list: AntigravityStandIn.release(raw), payload: Answer(body: raw)]
        expect(await refusal(table) == AntigravitySetupText.notUnpacked, "A download that cannot be unpacked is not installed")
        spot = place(base)
        try fm.createDirectory(at: spot.program.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data("ALREADY THERE".utf8).write(to: spot.program)
        AntigravityStandIn.serve(good)
        result = await outcome(setUp(spot))
        let kept: Bool = spot.installed == Data("ALREADY THERE".utf8)
        tidy = spot.left.isEmpty && spot.beside == ["agy"]
        expect(result == AntigravitySetupText.notPlaced && kept && tidy,
               "A file that stands where the program belongs is never replaced, even one that cannot be run")

        // A home folder on a drive that cannot take a file by an exclusive move (exFAT here; some network home folders are alike):
        // the program's file is made there only if its name is free.
        let image = base.appendingPathComponent("home.dmg"), drive = base.appendingPathComponent("home-drive")
        try fm.createDirectory(at: drive, withIntermediateDirectories: false)
        func hdiutil(_ arguments: [String]) -> Int32 {
            let tool = Process()
            tool.executableURL = URL(fileURLWithPath: "/usr/bin/hdiutil")
            tool.arguments = arguments
            tool.standardOutput = FileHandle.nullDevice
            tool.standardError = FileHandle.nullDevice
            do { try tool.run() } catch { return -1 }
            tool.waitUntilExit()
            return tool.terminationStatus
        }
        let made: Int32 = hdiutil(["create", "-quiet", "-size", "20m", "-fs", "ExFAT", "-volname", "SDHOME", "-o", image.path])
        let attached: Int32 = made == 0 ? hdiutil(["attach", "-quiet", "-nobrowse", "-mountpoint", drive.path, image.path]) : -1
        if attached != 0 { print("FAIL: the exFAT image for the home folder could not be made (\(made), \(attached))"); exit(1) }
        let away = Place(root: place(base).root, program: drive.appendingPathComponent("home/.local/bin/agy"))
        var runs = false, stays = false, again = ""
        do {
            // The image is let go whatever happens here.
            defer { if hdiutil(["detach", "-quiet", drive.path]) != 0 { _ = hdiutil(["detach", "-force", "-quiet", drive.path]) } }
            AntigravityStandIn.serve(good)
            result = await outcome(setUp(away))
            placed = result == "installed" && away.installed == program
            tidy = away.left.isEmpty && away.beside == ["agy"]
            runs = fm.isExecutableFile(atPath: away.program.path)
            if placed { try? Data("CAME MEANWHILE".utf8).write(to: away.program) }
            AntigravityStandIn.serve(good)
            again = await outcome(setUp(away))
            stays = away.installed == Data("CAME MEANWHILE".utf8) && AntigravityStandIn.requests.isEmpty
        }
        expect(placed && tidy && runs, "On a drive that cannot take a file by an exclusive move, the program's file is made under its free name and can be run")
        expect(again == "installed" && stays, "and a program that is there is left alone on such a drive too")

        // Google's real program, where this run was given a copy that was downloaded before (list.json and payload.tar.gz, as Google
        // served them): the checksum, the unpacking and StatsDirect's own check of Google's signature, without the network.
        if let saved = ProcessInfo.processInfo.environment["STATSDIRECT_ANTIGRAVITY_SAVED"], !saved.isEmpty {
            let folder = URL(fileURLWithPath: saved)
            let real = try Data(contentsOf: folder.appendingPathComponent("payload.tar.gz"), options: .mappedIfSafe)
            let named = try Data(contentsOf: folder.appendingPathComponent("list.json"))
            guard let fields = try JSONSerialization.jsonObject(with: named) as? [String: Any], let address = fields["url"] as? String else {
                print("FAIL: the saved release list is not Google's list"); exit(1)
            }
            spot = place(base)
            AntigravityStandIn.serve([list: Answer(body: named), address: Answer(body: real)])
            let genuine = AntigravityInstallation(root: spot.root, program: spot.program, configuration: AntigravityStandIn.configuration)
            let began = ProcessInfo.processInfo.systemUptime
            result = await outcome(genuine)
            let size = (try? fm.attributesOfItem(atPath: spot.program.path)[.size] as? NSNumber)?.int64Value ?? 0
            let signed: Bool = GeminiConfiguration.signedByGoogle(spot.program)
            print("SAVED DOWNLOAD \(real.count) bytes, program \(size) bytes, version \(fields["version"] ?? "?"), \(Int(ProcessInfo.processInfo.systemUptime - began)) s")
            tidy = spot.left.isEmpty && spot.beside == ["agy"]
            placed = result == "installed" && size > 100_000_000
            expect(placed && signed && tidy,
                   "Google's real Antigravity CLI, from a saved download, matches the checksum in Google's release list, unpacks, carries Google's signature by StatsDirect's own check and is put in place, and nothing else is left behind")
            try fm.removeItem(at: spot.program)
            expect(!fm.fileExists(atPath: spot.program.path), "The program from the saved download is deleted again")
        } else {
            print("NOT RUN: Google's real Antigravity CLI from a saved download needs STATSDIRECT_ANTIGRAVITY_SAVED=<folder>")
        }
        // The same over the network, from Google, into a folder of this run. Only with approval: it downloads about 110 MB.
        if ProcessInfo.processInfo.environment["ANTIGRAVITY_DOWNLOAD_APPROVED"] == "1" {
            spot = place(base)
            let live = AntigravityInstallation(root: spot.root, program: spot.program)
            let seen = AntigravitySteps()
            let began = ProcessInfo.processInfo.systemUptime
            result = await outcome(live, steps: seen)
            let size = (try? fm.attributesOfItem(atPath: spot.program.path)[.size] as? NSNumber)?.int64Value ?? 0
            let total = seen.all.last { $0.total != nil }?.total ?? 0
            print("REAL DOWNLOAD \(total) bytes in \(Int(ProcessInfo.processInfo.systemUptime - began)) s from \(live.releaseList?.absoluteString ?? ""); steps: \(seen.names.joined(separator: " | "))")
            let signed: Bool = GeminiConfiguration.signedByGoogle(spot.program)
            placed = result == "installed" && size > 100_000_000
            tidy = spot.left.isEmpty && seen.names == expected
            expect(placed && signed && tidy,
                   "Google's real Antigravity CLI is downloaded, matches the checksum in Google's release list and carries Google's signature, and nothing else is left behind")
            try fm.removeItem(at: spot.program)
            expect(!fm.fileExists(atPath: spot.program.path), "The downloaded program is deleted again")
        } else {
            print("NOT RUN: the real download of Google's Antigravity CLI needs ANTIGRAVITY_DOWNLOAD_APPROVED=1")
        }
    }
}
