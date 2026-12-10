# Fix report: presentational-hint tier (ua-stylesheet-15 fix batch 1)

## HEADs

- Browser (C:\dev\nct-fix-ua), before: 5248fc9837f7f19e680e1764dd135d5cc4893c0c
  (the head of candidate/ua-stylesheet-15 at dispatch; tree clean).
  After: the fix commit carrying this report (parent is the before hash;
  the exact hash and the ls-remote match are recorded in the push
  verification below and in the handoff).
- Engine (C:\dev\nct-fix-ua-eng), before: 2ca6933d2780e0486a6875efb6525cfd1e72d5c9.
  After: f80cb38669398955abedaa9c295efdae2fa8d055 (one commit, Cascade.cs only).
- Browser submodule external\nct-layout-engine: 2ca6933 -> f80cb38
  (fetched from C:\Users\jprat\Documents\GitHub\nct-layout-engine and checked
  out; the browser build compiles the engine from this path).
- Natives: src\Nct.Browser.Core\JavaScript\native\win-x64\JavaScriptCore.dll
  SHA-256 EB2ABB0F3634540AEF2BF766D700EC49C04B2649E0ABAD0C93F40CFF1767DB52,
  matches the dispatch value. No natives copied or fetched.

Baseline at dispatch (Kavi, this exact tree): Checks 3810/0, ParityChecks exit 0.

## Defect

Presentational hints were offered at author tier 1, specificity (0, 0, 0),
order 1_000_000. Author rules carry Order = their index in the global
allRules list, always far below 1_000_000, so a hint beat every
zero-specificity author rule (*, :where()). Per CSS Cascade 5 (pinned Tier A
text), hints enter below the author origin: any author declaration beats any
hint. Three of the four integrator arms failed on the candidate (td/align
with * and :where, body/bgcolor with *); the positive-specificity arm was
already correct.

## Fix shape chosen: shape 1 (hint order below every author index)

The cascade key is (Tier, LayerKey, Specificity, Order, Sequence). Author
rule Order values are global allRules indices, hence always >= 0 (author
indices start after the UA sheet's rule count). Hints keep tier 1 and
specificity (0, 0, 0) and take order -1, provably below every author index:

- hint vs UA normal rule: tier 1 > tier 0 decides, order irrelevant --
  every hint still beats every UA rule (section 280 pre[wrap]/td[nowrap]
  pins unaffected).
- hint vs zero-specificity author rule: tier and specificity tie, author
  index (>= 0) beats hint order (-1) on order.
- hint vs positive-specificity author rule: specificity decides, as before.
- hint vs inline style: tier 2 > tier 1, as before; author !important
  (tier 3) still beats hints; UA !important (tier 5) still beats hints.

Shape 2 (a distinct sub-tier) would have required touching TierOf and every
tier comparison; shape 1 reuses the existing ordering with a one-literal
change per offer site and leaves layered-author semantics untouched.

All three hint offer sites take the same treatment (a repo-wide search for
`, 1, new(0, 0, 0), 1_000_000` found exactly these three, no others remain):

- Hint() local function (~line 1042): order 1_000_000 -> -1, plus a comment
  recording why -1 wins the order tiebreak and keeps the tier gap.
- cellpadding direct Offer (~line 1133): same change.
- th-centering direct Offer (~line 1349): same change.

No UA rule text changed. The three deliberate spec-over-Chrome
disagreements (hr[size][color] border width, div[align] text-align, caption
centering) are untouched.

## Files changed

- Engine: csharp\Nct.Layout\Browser\Cascade.cs (commit f80cb38).
- Browser: src\Nct.Browser.Checks\Program.cs (4 pins added to the section
  280 block; no existing pin modified).
- Browser: external\nct-layout-engine gitlink 2ca6933 -> f80cb38.
- Browser: fix-report.md (this file).

## Pins added (4; 3810 -> 3814)

New pages carry their own author <style> blocks so the existing ua280 page
(and its pins, e.g. th centering) is unaffected. Expectations are Chrome
158's measured behaviour:

1. `* { text-align: left; }` vs td[align=right] -> text-align: left.
2. `:where(td) { text-align: left; }` vs td[align=right] -> text-align: left.
3. `* { background-color: rgb(0,0,255); }` vs body[bgcolor=red] ->
   background-color rgb(0,0,255) (NCT serializes background-color without
   spaces, pinned as the NCT actual per the section idiom).
4. Control: `td { text-align: left; }` vs td[align=right] -> left.

## Gates (exact tree as committed)

- Checks build: Nct.Browser.sln, Debug, exit 0, 0 errors (fix-build.log;
  fix-build2.log after the pin serialization correction).
- Checks run: fix-checks5.log, process exit 0. '^ok: ' line count: 3814.
  Case-sensitive scan for 'CHECK FAILED': no matches.
- ParityChecks: build exit 0, 0 errors (fix-parity-build.log); run from
  external\nct-layout-engine\csharp\ParityChecks, exit 0, all suites passed
  (fix-parity.log).
- Kavi runs the kevlar replay in verification; not run here.

Gate history (for the record): two early attempts died before section 280
in unrelated areas -- an AbortSignal.timeout timing check and a native
Skia 0xC0000005 in section 81 paint -- and one attempt hung at a
fetch-coordination gate and was terminated. The next attempt reached the
new pins and exposed only the background-color serialization spelling in
pin 3 above (product behaviour was already correct: the author rule beat
the hint); the expectation was corrected to the NCT actual with no product
change. The final run (fix-checks5.log) is clean end to end.

## Push verification

- Engine: git push agent HEAD:candidate/ua-stylesheet-15 from
  C:\dev\nct-fix-ua-eng; git ls-remote agent candidate/ua-stylesheet-15
  reads f80cb38669398955abedaa9c295efdae2fa8d055 (matches local HEAD).
- Browser: git push agent HEAD:candidate/ua-stylesheet-15 from
  C:\dev\nct-fix-ua; ls-remote value recorded in the handoff, verified
  equal to the local fix-commit HEAD.

## Stop-rule questions: none.

No existing pin expectation was modified; no surface beyond the sanctioned
(Cascade.cs hint offers; section 280 pins; submodule gitlink; this report)
was touched. No decision is pending.
