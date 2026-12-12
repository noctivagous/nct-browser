# WHATWG long-document programme -- measured analysis and optimisation sequence

Status: stage 1 DONE on candidate (browser candidate/relayout-waste @ 5015d9a, "Avoid redundant navigation relayouts"; gates Checks 3752 assertions passed, ParityChecks all groups passed; not yet integrated). Stages 2-4 not started. This document supersedes the pre-measurement characterisation recorded at LED-89 / reconciliation Group 6, whose figures (~130-144 s per pass, memory past 8 GB, "tens of thousands of elements") were all refuted or corrected by the measurements below.

Measured 2026-12-09 by CLI editor agents; evidence files are rig-local (see section 7).

## 1. The workload

Saved response of https://html.spec.whatwg.org/ (live standard as updated 8 December 2026), retained at whatwg-probe/standard.html in the main browser checkout:

- 16,074,957 bytes; SHA-256 821fee4add9b1d4cebfe45b7a87dbb180a0f85c5d2ac5433dc7134da6f6a0886
- ~342,126 start-tag elements in source; finished DOM 342,126 elements / 742,463 total nodes (the page's scripts add no net elements)
- Source resource tags: 4 script, 5 link, 64 image (source counts)

Both browser traces used this file served locally (http://127.0.0.1:18765/standard.html) with dependent resources missing (relative resources errored; external requests blocked). Chrome's load time is therefore a floor; NCT's resource-dependent passes saw empty collections, which is itself load-bearing evidence in section 4.

## 2. Chrome baseline (Chrome for Testing, same local file)

- First contentful paint: 1.12 s after navigation
- Load event end: 7.37 s
- Peak memory: not captured

## 3. NCT trace (Debug snapshot, same local file, before stage 1)

- Publication at 6.47 s; first page paint at 109.86 s; script stage completed at 264.11 s; run stopped at ~298 s during a fourth relayout -- the load did not complete.
- Three full passes completed: 101.35 s, 70.13 s, 79.50 s. Per pass: Cascade.ComputeWithPseudos 10-15 s over all 342,126 elements; BoxGeneration.Generate 5-9 s (713,047 box nodes); DocumentLayout.Layout 55-81 s, producing 1,079,008 fragments per pass.
- First paint touched 297 of 1,079,008 fragments (~0.028%).
- Sampled peak memory 3.44 GB private / 3.26 GB working set. Heap snapshot during pass 1: 1.114 GB managed shallow; BoxData ~177 MB, DOM object types ~107 MB, box tree nodes ~40 MB, fragments ~36 MB (partial, mid-layout), ComputedStyle objects 10.95 MB shallow with style dictionary entry arrays 34.84 MB. Type-level shallow sizes, not exclusive retained sizes.

Prior claims settled: "~130 s per full pass" REFUTED (70-101 s; the 101 s pass included heap-dump interference). "Memory past 8 GB" REFUTED for the observed interval (3.44 GB sampled peak); a completed load's peak remains unmeasured.

## 4. Why the passes happen -- relayout triggers

RelayoutCore treats the cached layout as valid only when document version, style/image/frame/animation revisions, viewport dimensions and interaction state all match; a miss reruns cascade, box generation and layout over the whole document. Cache-miss reason logging was added in stage 1; before it, pass 4's cause was unattributable from the log.

What the recorded passes establish:

- Pass 1: publication -> paint-triggered layout at the real viewport (1084 px), started 6.54 s.
- Pass 2: the pre-script checkpoint in RunScriptsAsync found context.Layout still null (pass 1 in progress) and LastViewportWidth unset, and ran a competing full pass at its 1024 px fallback. Font and image revisions also advanced during pass 1.
- Pass 3: post-script recollection bumped StyleRevision unconditionally (zero author sheets were collected before or after scripts; all four sheet requests failed), the width returned to 1084, and the document version had advanced.
- Pass 4: paint requested after navigation settled; exact cause unmeasured (pre-logging).

Defect classes (both fixed in stage 1):

1. Checkpoint coordination: the pre-script checkpoint must wait for / reuse an in-progress layout at the actual viewport instead of starting a fallback-width pass. (The headless host now supplies its requested dimensions via SetViewport before navigation.)
2. No-change revision bumps: stylesheet revision now advances only when the collected sheet identity changes; font revision only when a face is registered; image revision on acceptance, not at an empty collection's completion. AcceptImage recording real intrinsic dimensions remains a genuine change.

Trigger inventory (code-derived; scope = what a miss currently invalidates -- always the full pipeline): initial publication/first paint; initial author styles (awaited before publication); post-script stylesheet recollection; font collection (after publication and after scripts); images; the pre-script layout checkpoint; script and lifecycle DOM mutations (any document-version change); viewport dimensions (>=0.5 px difference); child frame arrival; animation/interaction state. A surface invalidation alone does not force a pass -- the cache test decides.

After stage 1, the same trace shows exactly three passes, all at 1084 px, with logged reasons: (1) initial layout, (2) frame-revision, (3) document-version. No 1024 px pass. First paint 57.09 s -- NOT a controlled comparison (older snapshot and heap-dump overhead in the before run); eliminating later passes does not itself remove the full first-layout barrier.

## 5. First-paint blocker

Two boundaries, both established from code:

1. Import: BrowserPageView.NavigateCoreAsync (~line 514) awaits the fetch, passes the complete page.Bytes to BrowserDocumentSlot.Load, collects author styles, and only then publishes. Progressive presentation can show a fully imported, styled document while images load; it cannot publish a parsed prefix.
2. Paint: PaintCore relayouts the whole document before FragmentPainter.Paint. First-screen output can depend on information outside the visible nodes (stylesheets and selectors, ancestor/sibling context, intrinsic sizing, positioned or later content); the dependencies vary by page. The trace establishes that this implementation waits for its whole-document operations, not that every element is inherently needed for the first screenful.

## 6. Costed options and the sequence

Estimates are inferences from the measured split (representative pass ~ 10-15 s cascade + 5-9 s boxes + 55-81 s layout), not benchmarks.

1. Eliminate redundant passes -- DONE (stage 1). Worth ~70-80 s per safely eliminated pass; no direct first-paint improvement. Risks managed: stale geometry for scripts, lost invalidations during a pass.
2. Scoped style/layout invalidation -- valuable for updates, in proven classes only (a subtree is not always a correct layout boundary: ancestors/siblings selectors, inheritance, intrinsic sizes, floats/tables/flex/grid, downstream shifts). Reusable fraction unmeasured; do not assume 90%.
3. Incremental import / prefix publication -- necessary to go below the 6.47 s publication floor, but NOT a standalone fix: prefix painting also needs viewport-first style and layout. Very high build cost (fetch, parser, publication, script lifecycle). Risks: late stylesheets revising earlier content, parser-blocking scripts and document.write, anchors/find-in-page against unparsed targets, premature readiness claims.
4. Viewport-first layout -- the strongest direct attack on first paint (attacks the 55-81 s layout stage; first paint needed 297 of 1,079,008 fragments). Must also scope cascade and box work. Risks: intrinsic sizing from later content, floats/positioned/fixed elements, page height/scrollbar/anchor/geometry-query correctness; needs explicit correction policy.
5. Reduce layout cost per pass -- profile first. Sensitivity only: 25% off layout saves 13.7-20.1 s per pass. The evidence kills a cascade-only programme as the route to the target (cascade is 10-15 s of a ~80 s pass), not cascade optimisation as a smaller improvement.
6. Memory representation/reuse -- a diet alone is NOT the programme: eliminating all measured BoxData (~177 MB) explains only ~5% of the 3.44 GB sampled peak. Reuse across passes belongs with scoped invalidation, after allocation profiling.

Sequence: (1) redundant-pass elimination [done]; (2) profile the 55-81 s layout stage and allocation churn, fix the measured hot path, and identify safe narrow invalidation classes; (3) viewport-first style/box/layout with conservative fallbacks; (4) incremental import and prefix publication, combined with (3), toward Chrome's shape (~1 s top, completion taking as long as it takes).

Explicit non-goals: no timeout, no size limit, no pagination, no refusing the page. Do not promise a one-second result until the incremental pipeline is measured against a complete resource mirror with correctness cases for late dependencies.

## 7. Evidence (rig-local, not in this repo)

- whatwg-probe/ in the main browser checkout: standard.html (the saved page, section 1), heap-stat.txt, nct-run.log, nct-memory.csv
- C:/Users/jprat/Documents/GitHub/relayout-verification/whatwg-final.log -- the after-stage-1 trace
- Analysis provenance: measurement and options reports relayed in the "Advice for browser engine development" chat, 2026-12-09; stage-1 implementation by a CLI editor agent, committed by Kavi (the editor's sandbox could not write Git metadata).

## Addendum -- 2026-12-09 (section 283 integration; stage 3 first slice)

Stage 1 is integrated on main at ledger section 283 (browser 1bbd694 + a8d10a2 + 5c0ab53 on 9daaebb). The (b)-form conditioning of the checkpoint wait is part of the landed shape: a host that has reported no viewport proceeds at the last known viewport or the 1024x768 fallback, and a viewport reported during fallback layout is detected and laid out again before scripts run. The ledger entry carries the full arc (the first form's verification stop, decision (a), the user's reversal to (b)) and the standing host contract.

Stage 3 (viewport-first) -- first slice STOPPED, not implemented (external editor, in its viewport worktrees; no source changes, no commits). No safe way was established to hand a partial layout to paint while guaranteeing that synchronous geometry reads receive the completed layout -- the completion fence. The fence enumeration (every synchronous geometry-read entry point, plus a completion contract for the layout object) is stage 3's named blocker and its first deliverable when the work resumes.

Fresh baseline on the slice's branch (the same saved document, local mirror): first paint 62.28 s; four passes at 56.5 / 64.7 / 76.1 / 69.4 s.

Probe evidence (temporary instrumentation, removed): a stop after 11,635 fragments at y = 23,093.6 px was possible; the partial layout and the full layout produced identical viewport pixels when painted with the live document. Painting the partial through the existing snapshot path differed by 7,550 px -- a second, separate observation, recorded as such.

## Addendum -- 2026-12-12 (Stage 3 candidate)

The completion fence was recorded separately in browser commits 9861b6a and 828adba. The prefix slice keeps its fragment/style pair in a separate provisional state and paints it only through the live-document path. Complete publication and fenced geometry reads use a fresh full layout; scroll input forces that completion. The slice conservatively bails for constructs whose viewport result is not established by the prefix, and starts only for source documents of at least 65,536 bytes. That threshold was selected from local-mirror probes, not from a claim that all pages above it benefit.

On the saved 16,074,957-byte WHATWG document (SHA-256 821fee4add9b1d4cebfe45b7a87dbb180a0f85c5d2ac5433dc7134da6f6a0886), a headless live-paint local-mirror probe logged first paint at 18.073 s against the earlier same-branch baseline of 62.28 s. The provisional and completed viewport PNGs were byte-identical. Four complete-pass phase times were 46.751 / 47.541 / 54.825 / 55.151 s; the earlier baseline recorded 56.52 / 64.67 / 76.10 / 69.39 s. The host procedure was not verified to be identical to the baseline, so this is a qualified comparison. Completion recomputes the full layout: the intended win is first paint, not total time. The detailed probe and gate evidence is retained in the Stage 3 stop-report.
