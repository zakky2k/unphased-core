# Contributing to Unphased Core

Start a branch from a clean checkout. Follow [Build and test](README.md#build-and-test).
The solution exercises calculations and compiles the Windows renderer.
For calculation changes include a regression test with independently justified
expected values. For scene or GPU changes also follow [Verification](README.md#verification)
and record the backend used. A CPU result alone cannot qualify GPU behaviour.

Describe the affected contracts, compatible consumer revisions, commands and
results in the change request. Land the shared change first. Consumers should
then pin its full commit and a fresh package version together, regenerate
their local feeds and run their own integration tests.

Keep the [MPL text](LICENSE.txt) and source notices intact. Document the
origin, redistribution terms and licence text of added dependencies in
[third-party notices](THIRD-PARTY-NOTICES.txt). Check [asset credits](tools/orrery/ASSETS.md)
and [Three.js terms](tools/orrery/THREE-LICENSE.txt) for scene assets.

## Line endings

Use LF for ordinary text and CRLF for Windows batch files. Git stores both as LF.
Keep binary resources and files marked `-text` byte-for-byte intact. Check
`.gitattributes` before editing a fixture or a file with a recorded checksum.
Use a fresh checkout after adopting these rules. Existing files can retain
their old endings even when Git reports a clean tree. Preserve local work
and avoid changing global Git settings or rewriting the entire checkout.
