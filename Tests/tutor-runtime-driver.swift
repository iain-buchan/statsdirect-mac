import Foundation
import Darwin

@main struct TutorRuntimeTests {
    static func check(_ value: Bool, _ message: String) throws {
        guard value else { throw TutorRuntimePackage.failure("FAIL: "+message) }
        print("PASS: "+message); fflush(stdout)
    }
    static func rejects(_ message: String, _ action: () async throws -> Void) async throws {
        do { try await action() } catch { try check(true,message); return }
        throw TutorRuntimePackage.failure("FAIL: "+message)
    }
    static func main() async {
        // A copy of this program, started from inside a test component, stands for a component still in use.
        if CommandLine.arguments.contains("--stay") { sleep(120); exit(0) }
        do { try await run() } catch { print(error.localizedDescription); fflush(stdout); exit(1) }
    }
    static func run() async throws {
        let manager=FileManager.default, repo=URL(fileURLWithPath:manager.currentDirectoryPath)
        let resources=repo.appendingPathComponent("Content/Tutor")
        let pinned=try TutorRuntimePackage.load(resources)
        try check(pinned.files.count == 5 && pinned.version == "0.177.1","trusted metadata loads the exact pinned Apple Silicon package")
        for url in ["http://github.com/openai/codex", "https://github.com.evil.invalid/", "https://user:secret@release-assets.githubusercontent.com/file", "https://release-assets.githubusercontent.com:444/file", "file:///tmp/runtime"] {
            try check(!pinned.permits(URL(string:url)),"download refuses untrusted destination "+url.replacingOccurrences(of:"user:secret@",with:"credentials@"))
        }
        try check(pinned.permits(pinned.url) && pinned.permits(URL(string:"https://release-assets.githubusercontent.com/example")),"official release and GitHub CDN are allowed")
        let work=repo.appendingPathComponent(".build/runtime-tests-"+UUID().uuidString)
        try manager.createDirectory(at:work,withIntermediateDirectories:true)
        defer { try? manager.removeItem(at:work) }
        let fixture=work.appendingPathComponent("fixture"), archive=work.appendingPathComponent("fixture.tar.gz")
        try manager.createDirectory(at:fixture.appendingPathComponent("bin"),withIntermediateDirectories:true)
        let executable=fixture.appendingPathComponent("bin/codex-app-server")
        try Data("#!/bin/sh\nexit 0\n".utf8).write(to:executable)
        try manager.setAttributes([.posixPermissions:0o755],ofItemAtPath:executable.path)
        try check(try TutorRuntimePackage.run("/usr/bin/tar",["-czf",archive.path,"-C",fixture.path,"bin"]) == 0,"test package created")
        let files=["bin/codex-app-server":TutorRuntimePackage.File(size:try Data(contentsOf:executable).count,sha256:try TutorRuntimePackage.digest(executable))]
        let digest=try TutorRuntimePackage.digest(archive)
        func package(_ url: URL) -> TutorRuntimePackage {
            TutorRuntimePackage(version:"0.0.1",url:url,sha256:digest,maximumBytes:1024*1024,teamIdentifier:pinned.teamIdentifier,signingIdentifier:pinned.signingIdentifier,files:files)
        }
        let server=Process(); server.executableURL=URL(fileURLWithPath:"/usr/bin/python3")
        let portFile=work.appendingPathComponent("port")
        server.arguments=[repo.appendingPathComponent("Tests/tutor-runtime-http.py").path,archive.path,portFile.path]
        server.standardOutput=FileHandle.nullDevice;server.standardError=FileHandle.nullDevice
        try server.run();defer {server.terminate();server.waitUntilExit()}
        // macOS can take some seconds over a program's first start.
        for _ in 0..<1500 where !manager.fileExists(atPath:portFile.path) {try await Task.sleep(nanoseconds:20_000_000)}
        let port=try String(contentsOf:portFile,encoding:.utf8)
        func endpoint(_ path:String) -> URL {URL(string:"http://127.0.0.1:"+port+path)!}
        let testPackage=package(endpoint("/archive")), root=work.appendingPathComponent("installed")
        let installed=try await TutorRuntimeInstallation.install(testPackage,root:root,resources:resources,progress:{_ in},publisher:{_ in})
        try check(manager.isExecutableFile(atPath:installed.appendingPathComponent("bin/codex-app-server").path),"HTTP download is checked, extracted and promoted")
        try check(try String(contentsOf:installed.appendingPathComponent("LICENSE"),encoding:.utf8) == String(contentsOf:resources.appendingPathComponent("Runtime-LICENSE"),encoding:.utf8),"official license is retained")
        let abandoned=root.appendingPathComponent(".staging-"+UUID().uuidString)
        try manager.createDirectory(at:abandoned,withIntermediateDirectories:false)
        try Data("interrupted download".utf8).write(to:abandoned.appendingPathComponent("package.tar.gz"))
        let reused=try await TutorRuntimeInstallation.install(testPackage,root:root,resources:resources,progress:{_ in},download:{_ in throw TutorRuntimePackage.failure("Unexpected download")},publisher:{_ in})
        try check(reused.path == installed.path,"intact installation reuses cached files without any download")
        try check(!manager.fileExists(atPath:abandoned.path),"retry removes staging left by a force-quit")
        try await rejects("unsigned test executable cannot pass OpenAI publisher verification") {try testPackage.verifyPublisher(installed)}
        let marker=root.appendingPathComponent("other-version/keep")
        try manager.createDirectory(at:marker.deletingLastPathComponent(),withIntermediateDirectories:true)
        try Data("keep".utf8).write(to:marker)
        try Data("damaged".utf8).write(to:installed.appendingPathComponent("bin/codex-app-server"))
        try await rejects("tampered installed bytes are rejected") {try testPackage.verifyFiles(installed)}
        try await rejects("failed repair never replaces the existing installation") {
            _=try await TutorRuntimeInstallation.install(testPackage,root:root,resources:resources,progress:{_ in},publisher:{_ in throw TutorRuntimePackage.failure("Test publisher rejection")})
        }
        try check(try String(contentsOf:installed.appendingPathComponent("bin/codex-app-server"),encoding:.utf8) == "damaged","existing bytes survive failed verification during repair")
        _=try await TutorRuntimeInstallation.install(testPackage,root:root,resources:resources,progress:{_ in},publisher:{_ in})
        try testPackage.verifyFiles(installed)
        try check(manager.fileExists(atPath:marker.path),"corrupt install repairs atomically without changing other versions")
        for path in ["/404","/redirect","/invalid","/oversize","/truncated"] {
            let badRoot=work.appendingPathComponent("fault-"+path.dropFirst())
            try await rejects("rejects "+path+" and leaves no installed runtime") {
                _=try await TutorRuntimeInstallation.install(package(endpoint(path)),root:badRoot,resources:resources,progress:{_ in},publisher:{_ in})
            }
            try check(try manager.contentsOfDirectory(atPath:badRoot.path) == [".install.lock"],"failed "+path+" cleans its staging files")
        }
        let cancelRoot=work.appendingPathComponent("cancel")
        let cancelling=Task {try await TutorRuntimeInstallation.install(package(endpoint("/slow")),root:cancelRoot,resources:resources,progress:{_ in},publisher:{_ in})}
        try await Task.sleep(nanoseconds:150_000_000)
        try await rejects("second process/install is refused while the directory lock is held") {
            _=try await TutorRuntimeInstallation.install(testPackage,root:cancelRoot,resources:resources,progress:{_ in},publisher:{_ in})
        }
        cancelling.cancel()
        try await rejects("cancellation interrupts the download") {_ = try await cancelling.value}
        try check(try manager.contentsOfDirectory(atPath:cancelRoot.path) == [".install.lock"],"cancel cleans partial download before returning")
        _=try await TutorRuntimeInstallation.install(testPackage,root:cancelRoot,resources:resources,progress:{_ in},publisher:{_ in})
        try check(true,"cancelled installation retries successfully")
        let rejectedRoot=work.appendingPathComponent("publisher")
        try await rejects("publisher failure never promotes extracted bytes") {
            _=try await TutorRuntimeInstallation.install(testPackage,root:rejectedRoot,resources:resources,progress:{_ in})
        }
        try check(try manager.contentsOfDirectory(atPath:rejectedRoot.path) == [".install.lock"],"publisher rejection cleans staging")
        let symlink=work.appendingPathComponent("symlink")
        try manager.createSymbolicLink(at:symlink,withDestinationURL:root)
        try await rejects("symbolic-link installation root is rejected") {
            _=try await TutorRuntimeInstallation.install(testPackage,root:symlink,resources:resources,progress:{_ in},publisher:{_ in})
        }
        try manager.createSymbolicLink(at:installed.appendingPathComponent("extra"),withDestinationURL:executable)
        try await rejects("an extra symlink invalidates the cached runtime") {try testPackage.verifyFiles(installed)}
        try manager.removeItem(at:installed.appendingPathComponent("extra"))
        let metadata=work.appendingPathComponent("metadata"); try manager.createDirectory(at:metadata,withIntermediateDirectories:true)
        try JSONEncoder().encode(testPackage).write(to:metadata.appendingPathComponent("runtime.json"))
        try await rejects("production metadata loader rejects loopback/insecure package URLs") {_ = try TutorRuntimePackage.load(metadata)}
        // Earlier versions of the component are removed once the pinned one has passed its check.
        let store=work.appendingPathComponent("store"), absent=work.appendingPathComponent("no-store")
        func exists(_ url: URL) -> Bool { manager.fileExists(atPath:url.path) }
        func component(_ name: String, in place: URL, version: String? = nil, sha256: String? = nil) throws -> URL {
            let folder=place.appendingPathComponent(name)
            try manager.createDirectory(at:folder.appendingPathComponent("bin"),withIntermediateDirectories:true)
            try Data("earlier".utf8).write(to:folder.appendingPathComponent("bin/codex-app-server"))
            if let version, let sha256 {
                try JSONSerialization.data(withJSONObject:["version":version,"sha256":sha256]).write(to:folder.appendingPathComponent("STATSDIRECT-RUNTIME.json"))
            }
            return folder
        }
        // The pinned version of these checks has numbers that a comparison as text would put in the wrong order.
        let kept=TutorRuntimePackage(version:"0.177.1",url:testPackage.url,sha256:testPackage.sha256,maximumBytes:testPackage.maximumBytes,
                                     teamIdentifier:testPackage.teamIdentifier,signingIdentifier:testPackage.signingIdentifier,files:testPackage.files)
        func clean(_ running: ((URL) -> Bool)? = nil) -> [String] {
            (running.map { TutorRuntimeInstallation.removeEarlierVersions(keeping:kept,root:store,running:$0) }
                ?? TutorRuntimeInstallation.removeEarlierVersions(keeping:kept,root:store)).sorted()
        }
        try check(TutorRuntimeInstallation.removeEarlierVersions(keeping:kept,root:absent).isEmpty && !exists(absent),"clean-up of a store that does not exist removes nothing and creates nothing")
        let earlierThanPinned=["0.99.0","0.177.0","0.176.9","0.99","0.0177.0"]
        let notEarlier=["0.177.1","0.1000.0","0.177.2","0.178.0","1.0.0","1","0.177","0.177.1.0","0.177.1.5","0..1","0.177.","","0.1234567890.0","0.-1.0","0.177.x"]
        try check(earlierThanPinned.allSatisfy { TutorRuntimeInstallation.isEarlier($0,than:"0.177.1") },"a version is earlier by its numbers, not by its text: 0.99.0 is before 0.177.1")
        try check(notEarlier.allSatisfy { !TutorRuntimeInstallation.isEarlier($0,than:"0.177.1") },"the pinned version, a later one (0.1000.0), one that cannot be read and one that may be either are not earlier")
        let id=UUID().uuidString
        try check(TutorRuntimeInstallation.leftover(".staging-"+id,".staging-") && TutorRuntimeInstallation.leftover(".removing-"+id,".removing-"),"a leftover folder has exactly the name the app gives one")
        try check([".staging-"+id.lowercased(),".staging-"+id+"-old",".staging-"+id+"x",".staging-backup",".staging-","x.staging-"+id,".staging-"+id.replacingOccurrences(of:"-",with:"")]
            .allSatisfy { !TutorRuntimeInstallation.leftover($0,".staging-") },"a name that only begins like a leftover folder's is not one")
        let a=String(repeating:"a",count:64), b=String(repeating:"b",count:64)
        let current=try component(kept.folderName,in:store,version:kept.version,sha256:kept.sha256)
        let earlier=try component("0.99.0-aaaaaaaaaaaa",in:store,version:"0.99.0",sha256:a)
        let inUse=try component("0.176.2-bbbbbbbbbbbb",in:store,version:"0.176.2",sha256:b)
        let later=try component("0.1000.0-aaaaaaaaaaaa",in:store,version:"0.1000.0",sha256:a)
        let otherPackage=try component("0.177.1-bbbbbbbbbbbb",in:store,version:"0.177.1",sha256:b)
        let shorter=try component("0.177-aaaaaaaaaaaa",in:store,version:"0.177",sha256:a)
        let otherShapes=try [("0.99","0.99-aaaaaaaaaaaa"),("0.99.0.1","0.99.0.1-aaaaaaaaaaaa"),("99","99-aaaaaaaaaaaa"),(".99.0",".99.0-aaaaaaaaaaaa"),("0.99.","0.99.-aaaaaaaaaaaa")]
            .map { try component($0.1,in:store,version:$0.0,sha256:a) }
        let unread=try component("0..1-aaaaaaaaaaaa",in:store,version:"0..1",sha256:a)
        let unmarked=try component("0.0.3-aaaaaaaaaaaa",in:store)
        let mismatched=try component("0.0.4-aaaaaaaaaaaa",in:store,version:"0.0.4",sha256:b)
        let otherName=try component("other-version",in:store,version:"0.0.0",sha256:a)
        let elsewhere=try component("0.0.5-aaaaaaaaaaaa",in:work.appendingPathComponent("elsewhere"),version:"0.0.5",sha256:a)
        let link=store.appendingPathComponent("0.0.5-aaaaaaaaaaaa")
        try manager.createSymbolicLink(at:link,withDestinationURL:elsewhere)
        let linkedMarker=try component("0.0.6-aaaaaaaaaaaa",in:store)
        let markerElsewhere=work.appendingPathComponent("elsewhere/marker-0.0.6.json")
        try JSONSerialization.data(withJSONObject:["version":"0.0.6","sha256":a]).write(to:markerElsewhere)
        try manager.createSymbolicLink(at:linkedMarker.appendingPathComponent("STATSDIRECT-RUNTIME.json"),withDestinationURL:markerElsewhere)
        let staging=store.appendingPathComponent(".staging-"+UUID().uuidString), cutShort=store.appendingPathComponent(".removing-"+UUID().uuidString)
        let notes=store.appendingPathComponent(".staging-notes"), file=store.appendingPathComponent("0.0.7-aaaaaaaaaaaa")
        let lookalikes=[".staging-"+UUID().uuidString.lowercased(),".staging-"+UUID().uuidString+"-old",".removing-"+UUID().uuidString+"x",".removing-keep"]
            .map { store.appendingPathComponent($0) }
        for folder in [staging,cutShort,notes]+lookalikes {
            try manager.createDirectory(at:folder,withIntermediateDirectories:false)
            try Data("left".utf8).write(to:folder.appendingPathComponent("part"))
        }
        try Data("a file with a version's name".utf8).write(to:file)
        let held=open(store.appendingPathComponent(".install.lock").path,O_CREAT|O_RDWR,0o600)
        try check(held >= 0 && flock(held,LOCK_EX|LOCK_NB) == 0,"test holds the installation lock as another copy would")
        let before=try manager.contentsOfDirectory(atPath:store.path).sorted()
        try check(clean({ _ in false }).isEmpty && (try manager.contentsOfDirectory(atPath:store.path).sorted()) == before,"nothing is removed while another copy holds the installation lock")
        flock(held,LOCK_UN); close(held)
        let removed=clean({ $0.lastPathComponent == inUse.lastPathComponent })
        try check(removed == [cutShort.lastPathComponent,staging.lastPathComponent,earlier.lastPathComponent].sorted(),"clean-up names the earlier version and the two leftovers, and nothing else")
        try check(!exists(earlier) && !exists(staging) && !exists(cutShort),"an earlier version this app installed is removed, with the folders a cut-short setup or removal left")
        try check(exists(current.appendingPathComponent("bin/codex-app-server")) && exists(current.appendingPathComponent("STATSDIRECT-RUNTIME.json")),"the current version stays")
        try check(exists(inUse.appendingPathComponent("bin/codex-app-server")) && exists(inUse.appendingPathComponent("STATSDIRECT-RUNTIME.json")),"a version with a program still running stays whole")
        try check(exists(unmarked.appendingPathComponent("bin/codex-app-server")),"a folder without the app's marker stays")
        try check(exists(mismatched.appendingPathComponent("bin/codex-app-server")),"a folder whose marker names another package stays")
        try check(exists(otherName.appendingPathComponent("bin/codex-app-server")) && exists(notes.appendingPathComponent("part")),"a folder with another kind of name stays, marker or not")
        try check(lookalikes.allSatisfy { exists($0.appendingPathComponent("part")) },"a folder whose name only begins like a leftover's stays")
        try check(exists(later.appendingPathComponent("bin/codex-app-server")) && exists(later.appendingPathComponent("STATSDIRECT-RUNTIME.json")),"a later version stays: it is another StatsDirect's download")
        try check(exists(otherPackage.appendingPathComponent("bin/codex-app-server")) && exists(otherPackage.appendingPathComponent("STATSDIRECT-RUNTIME.json")),"the pinned version under another package hash stays")
        try check(exists(shorter.appendingPathComponent("bin/codex-app-server")) && exists(unread.appendingPathComponent("bin/codex-app-server")),"a version that may not be earlier, or cannot be read, stays")
        try check(otherShapes.allSatisfy { exists($0.appendingPathComponent("bin/codex-app-server")) && !TutorRuntimeInstallation.isInstalledVersion($0) }
                  && TutorRuntimeInstallation.isInstalledVersion(later),"a marked folder whose version is not exactly three numbers is not the app's and stays, earlier or not")
        try check(exists(linkedMarker.appendingPathComponent("bin/codex-app-server")) && exists(markerElsewhere),"a folder whose marker is a link stays")
        try check((try? link.resourceValues(forKeys:[.isSymbolicLinkKey]).isSymbolicLink) == true && exists(elsewhere.appendingPathComponent("bin/codex-app-server")),"a link is neither removed nor followed")
        try check(exists(file) && exists(store.appendingPathComponent(".install.lock")),"files in the store stay")
        try check(!(try manager.contentsOfDirectory(atPath:store.path)).contains { TutorRuntimeInstallation.leftover($0,".removing-") || TutorRuntimeInstallation.leftover($0,".staging-") },"no renamed or staging folder of the app's own is left behind")
        let helper=inUse.appendingPathComponent("bin/helper")
        try manager.copyItem(at:URL(fileURLWithPath:CommandLine.arguments[0]).standardizedFileURL,to:helper)
        let staying=Process(); staying.executableURL=helper; staying.arguments=["--stay"]
        staying.standardOutput=FileHandle.nullDevice; staying.standardError=FileHandle.nullDevice
        try staying.run()
        var ended=false
        defer { if !ended { staying.terminate(); staying.waitUntilExit() } }
        try check(TutorRuntimeInstallation.hasRunningProgram(inUse) && !TutorRuntimeInstallation.hasRunningProgram(unmarked),"a program running from inside a component is found, and only there")
        try check(clean().isEmpty && exists(helper) && exists(inUse.appendingPathComponent("bin/codex-app-server")),"a component whose program is really running stays whole")
        staying.terminate(); staying.waitUntilExit(); ended=true
        try check(clean() == [inUse.lastPathComponent] && !exists(inUse),"once its program has ended, that version is removed at the next clean-up")
        try check(clean().isEmpty && exists(current.appendingPathComponent("bin/codex-app-server")),"a second clean-up finds nothing more to remove")
        if let index=CommandLine.arguments.firstIndex(of:"--real-root") {
            let realRoot=URL(fileURLWithPath:CommandLine.arguments[index+1]).standardizedFileURL
            let real=try await TutorRuntimeInstallation.install(pinned,root:realRoot,resources:resources,progress:{_ in})
            try await TutorRuntimeInstallation.verify(pinned,at:real)
            try check(true,"official runtime file hashes and OpenAI publisher signature verify after setup")
            _=try await TutorRuntimeInstallation.install(pinned,root:realRoot,resources:resources,progress:{_ in},download:{_ in throw TutorRuntimePackage.failure("Unexpected second download")})
            try check(true,"real signed runtime can be reused offline")
            print("REAL_RUNTIME="+real.appendingPathComponent("bin/codex-app-server").path)
        }
        print("PASS: runtime installation suite completed")
    }
}
