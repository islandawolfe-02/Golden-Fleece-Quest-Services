## What and why

<!-- One or two sentences: the behaviour that changes and the reason. -->

## Evidence (every box needs a link or a file name)

- [ ] A failing test was written first, and its failing output is kept in `evidence/` (the `RED` file)
- [ ] The same test passes after the change (the `GREEN` file), and the whole suite passes
- [ ] A rejection (a bad request, a stale version, a limit) leaves the stored state unchanged, and a test proves it
- [ ] No package was added, or the new package is exactly pinned, has an accepted ADR, and the vulnerability scan is attached
- [ ] No secret, kubeconfig or token is in the change
- [ ] Commit messages carry no attribution line
- [ ] Changes to supplied code are marked `P5 owned` and listed in the README table

## Limits and what was not checked

<!-- Be honest: what is PENDING (network, the Mac, CI) and what you did not run. -->
