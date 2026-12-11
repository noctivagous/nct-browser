# Batch 2 integration record (2026-12-11)

This integration starts at browser `e7a664a4415ebc0fecf2dfe9e91c0e743a45a8ff`
and engine `0c24ae9b626dffeba23c0095b9c134428cee7820`. No engine source or
gitlink was changed. The following browser changes are integrated in order:

| Section | Source | Integration |
| --- | --- | --- |
| 296 | Uncommitted worker blob/data fix in `C:\dev\nct-fix-worker-blob` | `1c9c54a`: applied its three-file patch; its original worktree remains unchanged. |
| 297 | Prepared fetch API port `e3b071c` (candidate `f212048`) | `7790a8c`: retained both the port's checks and existing sections 294/295 at the end-of-file conflict. |
| 298 | Fetch CORS candidate `f0fd249` | `d221dd1`: ported over section 297, renumbered its new section 284 checks, retained its documented updates to older CORS checks, and recorded the candidate checklist and report. |
| 299 | Subresource CORS candidate `b22cf64` | `2268474`: ported over 298, renumbered its new section 285 checks, and recorded the candidate checklist and report. |
| 300 | Service-worker candidate `bb1edde` and prepared conflicted tree at `C:\Users\jprat\Documents\GitHub\nct-browser-sw-integrate` | `73ab6f8`: ported a snapshot of the prepared working files, retained the newer CORS path after service-worker interception, and added the pilot checks as section 300. The prepared tree's duplicate, old-numbered dedicated-worker checks were omitted because section 289 already contains them. The original unmerged worktree was not changed. |

`61b829e` adds two checks for an active service worker alongside the new
cross-origin Fetch path: a granted cross-origin response reaches the network,
and an ungranted one still fails CORS. `9b28674` updates the current status
in the CORS and page-network documents while retaining earlier notes as history.
The separate workers-remainder candidate `4a233ce` depends on the pilot but
is not required by it; it is deliberately not included in this batch.

## Verification

- Section 296 alone: Checks build exit 0, 35.22 s; full Checks exit 0,
  8,362 `ok:` lines, no `CHECK FAILED`, 18 section 296 checks. Logs:
  `C:\dev\nct-batch2-blob-build.log` and
  `C:\dev\nct-batch2-blob-checks.log`.
- Sections 296-299: Checks build exit 0, 33.85 s; full Checks exit 0,
  8,466 `ok:` lines, no `CHECK FAILED`. Counts for 296/297/298/299 were
  18/24/48/30. Logs: `C:\dev\nct-batch2-fetch-build.log` and
  `C:\dev\nct-batch2-fetch-checks.log`.
- Final source at `9b28674`: Checks build exit 0, 29.67 s; full Checks exit
  0, 8,507 `ok:` lines, no `CHECK FAILED`. Counts for 296/297/298/299/300
  were 18/24/48/30/41. Both new cross-origin/service-worker checks passed.
  The renderer-process opt-in was skipped. Logs:
  `C:\dev\nct-batch2-final-build.log` and
  `C:\dev\nct-batch2-final-checks.log`.
- Engine ParityChecks exited 0 on the final source and engine gitlink; log:
  `C:\dev\nct-batch2-final-parity.log`. JavaScriptCore.dll SHA-256 was
  `EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52`;
  nctlexbor.dll SHA-256 was
  `8538FFA3C70C0DD4ED16734D5CD7CE077251459FFCE0D2B06F08C30224B1C595`.

The local logs are not committed. `plans/batch-2-evidence/blob-296` preserves
the original untracked blob candidate's Chrome fixtures, captures, scripts and
incomplete earlier build log; the scripts contain the original rig paths and
the incomplete log is not a passing build verdict. Candidate evidence and
known limitations for sections 298-300 are preserved in their checklists and
reports. This batch integrates those scoped implementations, not the named
unimplemented Fetch and service-worker remainders.
