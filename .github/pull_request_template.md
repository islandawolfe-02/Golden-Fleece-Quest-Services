## What and why

<!-- One or two sentences: the behaviour that changes and the reason. -->

## Evidence (link the result, or explain why the check is not applicable)

- [ ] A failing test was written first, and its failing output is kept in `evidence/` (the `RED` file)
- [ ] The same test passes after the change (the `GREEN` file), and the whole suite passes
- [ ] A rejection (a bad request, a stale version, a limit) leaves the stored state unchanged, and a test proves it
- [ ] No package was added, or the new package is exactly pinned, has an accepted ADR, and the vulnerability scan is attached
- [ ] No secret, kubeconfig or token is in the change
- [ ] Commit messages carry no attribution line
- [ ] Changes to supplied code are marked `P5 owned` and listed in the architecture document's owned-change inventory

## Limits and what was not checked

<!-- State exactly what ran, its scope, and any remaining verification. Do not present an incomplete check as a pass. -->
