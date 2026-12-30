# Contributing to Unphased Core

Start a branch from a clean checkout. Follow [Build and test](README.md#build-and-test).
The solution exercises calculations and compiles the Windows renderer.
For calculation changes include a regression test with independently justified
expected values. For scene or GPU changes also follow [Verification](README.md#verification)
and record the backend used. A CPU result alone cannot qualify GPU behaviour.

## Consumer compatibility

Describe the observable change and affected consumers in the change request. Keep host controls in the application. For a shared rule, supply a reproducible case and an edge case. For example, fix the observer, time scale, reference source and tolerance for a calculation across UTC midnight. Agreement between two callers of the same code cannot establish accuracy.

For a format change, test old and new readers with both data versions. Confirm unsupported inputs fail safely without changing existing data. Verify rollback and coordinate compatible readers before enabling new writes. Coordinate changes in scientific meaning even when the file layout is unchanged.

Land the shared change first. Package consumers should pin the full commit and fresh package version together, regenerate their local feeds and run integration tests. Record commands, results, compatible revisions and remaining gaps. Compatible consumers may upgrade independently. Distinguish library results from checks run by each consumer.

Prefer the smallest fixture that reproduces the boundary case. Preserve the reference source, precision and replay command. Keep generated build trees and routine diagnostic captures out of submissions.

## Licensing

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
