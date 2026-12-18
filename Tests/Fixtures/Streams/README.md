# Streamed replies shared with StatsDirect for Windows

`streams.json` is the file `tests/Learning/Fixtures/Streams/streams.json` of the Windows repository
(iain-buchan/statsdirect), copied unchanged from commit 7bc423691d5dd2b49d40beb1070d0a5fc89daf84.
Its SHA-256 is ec350d325b3d911a5b76e4bd92ac04eff7c7aacf9a35fbbc7b63dc60c4204317.

Every stream in it is synthetic. Both applications put each one through their real connection code for
Claude and for Microsoft Copilot, with the bytes arriving in pieces of nine sizes, and must reach the result
the file names: the same reply, or the same sentence for a reply that is not complete.

Windows is the master of this file. Do not edit it here: copy a newer one from a Windows revision, and
update the commit and the SHA-256 above. The Mac's runner is `sharedStreamChecks` in
`Tests/ai-streaming-checks.swift`; `Scripts/test-copilot.sh` runs it.
