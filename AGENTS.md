# Working on Unphased Core

Read the [component boundaries](README.md#component-boundaries) and
[contributor checks](CONTRIBUTING.md) before editing. Inspect the worktree
and preserve other contributors’ changes. Keep this checkout independently
buildable. Never add consumer source, local paths, private records or credentials.

For shared changes, identify readers and writers using the [compatibility guidance](CONTRIBUTING.md#consumer-compatibility).

Keep host-independent code free of WPF and consumer references. Change scene,
renderer and resource inputs at their source. Regenerate derived assets with
the corresponding tools and verify provenance. Preserve precision, test
fixtures and licence notices. Explain any expected numerical differences.
Update the README when ownership or build inputs change.

Run the applicable checks and report commands, results, skips and remaining
host coverage. Obtain maintainer approval for changes to shared contracts,
publication, signing, release tags or automation.
