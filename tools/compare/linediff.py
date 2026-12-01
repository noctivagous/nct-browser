#!/usr/bin/env python3
"""Line-level text comparison: Chrome for Testing (reference, via CDP)
against the live NCT Browser app (via GET /lines on its debug server).

Element boxes can agree while the words inside wrap at different places.
This tool compares, per text block (joined by DOM path):

  1. Resolved typography — the font family list, the typeface actually
     used (Chrome: CSS.getPlatformFontsForNode; NCT: the face its font
     resolver selected), size, weight, style, line height, letter and
     word spacing.
  2. Available width — the block's content width on both sides.
  3. Measured advances — the width of the text the two lines share, and
     of the first word they disagree on, plus its preceding space.
  4. The break decision — the candidate width each engine accounted when
     it chose to wrap, versus the space available.

and classifies the first difference: available width differs / different
font or fallback / measurement difference (shaping or spacing) /
line-builder decision difference. Blocks that exist on only one side
are reported too — a Chrome block with no NCT lines is missing output,
not a pass.

Usage:
    python linediff.py <url> [--all] [--json out.json]

Exit code 0 when every compared block wraps identically, 1 when a
difference is found, 2 when a side cannot be reached. Chrome for Testing
must be running with --remote-debugging-port=9223 (launch-side-by-side.ps1)
and the NCT app must be up (its debug server answers on 127.0.0.1:8797).
"""
import argparse
import json
import sys
import time
import urllib.parse

from compare import Cdp, CDP_HTTP, NCT_HTTP, http_json, http_text

sys.stdout.reconfigure(encoding="utf-8", errors="replace")

TOL = 0.6        # px: widths closer than this are "the same measurement"
DECISION_TOL = 1.0


# ---------------------------------------------------------------- NCT side

def nct_lines(url):
    http_text(f"{NCT_HTTP}/navigate?url={urllib.parse.quote(url, safe='')}", method="POST")
    deadline = time.time() + 30
    while time.time() < deadline:
        state = http_text(NCT_HTTP + "/state")
        if "fragments" in state and url.split("//")[-1].split("/")[0] in state:
            break
        time.sleep(0.4)
    time.sleep(0.5)
    data = http_json(NCT_HTTP + "/lines")
    return data


# -------------------------------------------------------------- Chrome side

LINES_JS = r"""
(() => {
  const pathOf = (el) => {
    const parts = [];
    for (let n = el; n && n.nodeType === 1; n = n.parentElement) {
      const tag = n.tagName.toLowerCase();
      let i = 0;
      for (let s = n.previousElementSibling; s; s = s.previousElementSibling)
        if (s.tagName.toLowerCase() === tag) i++;
      parts.unshift(tag + "[" + i + "]");
    }
    return "/" + parts.join("/");
  };
  window.__nctLineBlocks = [];
  const blocks = [];
  // A text block is a block-level element (display is not inline) whose
  // own text — its text nodes plus those of inline descendants, pruning
  // at nested block-level elements — is non-blank. Inline elements are
  // never blocks: their words belong to the containing block's lines,
  // which is how NCT attributes them too.
  const ownTextNodes = (el) => {
    const out = [];
    const walk = (n) => {
      for (const c of n.childNodes) {
        if (c.nodeType === 3) out.push(c);
        else if (c.nodeType === 1 && getComputedStyle(c).display === "inline") walk(c);
      }
    };
    walk(el);
    return out;
  };
  for (const el of document.querySelectorAll("body *")) {
    const cs = getComputedStyle(el);
    if (cs.display === "none" || cs.display === "inline" || cs.visibility === "hidden") continue;
    const textNodes = ownTextNodes(el);
    if (!textNodes.some(n => n.textContent.trim())) continue;
    const words = [];
    const isCjk = (ch) => /[\u2E80-\u9FFF\uF900-\uFAFF\uAC00-\uD7AF]/.test(ch);
    let prevEndedMidWord = false;
    for (const node of textNodes) {
      const text = node.textContent;
      // Words, with each CJK character as its own token — the same
      // segmentation NCT's line breaking uses (UAX #14 breaks between
      // CJK characters), so the two sides' word lists are comparable.
      const re = /[^\s\u2E80-\u9FFF\uF900-\uFAFF\uAC00-\uD7AF]+|[\u2E80-\u9FFF\uF900-\uFAFF\uAC00-\uD7AF]/g; let m;
      let firstInNode = true;
      while ((m = re.exec(text))) {
        const range = document.createRange();
        range.setStart(node, m.index);
        range.setEnd(node, m.index + m[0].length);
        const r = range.getBoundingClientRect();
        if (r.width === 0 && r.height === 0) continue;
        // A word split across text-node boundaries (an inline element
        // starting mid-word, script-inserted nodes) is ONE word in the
        // rendered text — Chrome shapes it joined, and NCT segments it
        // as one — so merge a continuation token into the previous word
        // instead of reporting the pieces. CJK tokens never merge: each
        // character is its own segment on both sides.
        const prev = words[words.length - 1];
        if (firstInNode && prevEndedMidWord && prev && m.index === 0 &&
            !isCjk(prev.text[prev.text.length - 1]) && !isCjk(m[0][0])) {
          const nx = Math.min(prev.x, r.x + scrollX);
          const nr = Math.max(prev.x + prev.w, r.x + scrollX + r.width);
          prev.text += m[0];
          prev.x = nx; prev.w = nr - nx;
          prev.h = Math.max(prev.h, r.height);
        } else {
          words.push({ text: m[0], x: r.x + scrollX, y: r.y + scrollY, w: r.width, h: r.height });
        }
        firstInNode = false;
      }
      prevEndedMidWord = text.length > 0 && !/\s/.test(text[text.length - 1]);
    }
    if (!words.length) continue;
    const rawLines = [];
    for (const w of words) {
      let line = rawLines.find(l => Math.abs(l.top - w.y) < 1.5);
      if (!line) { line = { top: w.y, words: [] }; rawLines.push(line); }
      line.words.push(w);
    }
    rawLines.sort((a, b) => a.top - b.top);
    const cv = document.createElement("canvas").getContext("2d");
    cv.font = cs.font;
    const rect = el.getBoundingClientRect();
    const bl = parseFloat(cs.borderLeftWidth), br = parseFloat(cs.borderRightWidth);
    const pl = parseFloat(cs.paddingLeft), pr = parseFloat(cs.paddingRight);
    const contentLeft = rect.x + scrollX + bl + pl;
    const contentWidth = rect.width - bl - br - pl - pr;
    blocks.push({
      path: pathOf(el),
      contentWidth, contentLeft,
      spaceWidth: cv.measureText(" ").width,
      typography: {
        fontFamily: cs.fontFamily, fontSize: cs.fontSize, fontWeight: cs.fontWeight,
        fontStyle: cs.fontStyle, lineHeight: cs.lineHeight,
        letterSpacing: cs.letterSpacing, wordSpacing: cs.wordSpacing,
      },
      lines: rawLines.map(l => {
        const ws = l.words.sort((a, b) => a.x - b.x);
        const left = Math.min(...ws.map(w => w.x)), right = Math.max(...ws.map(w => w.x + w.w));
        const top = Math.min(...ws.map(w => w.y)), bottom = Math.max(...ws.map(w => w.y + w.h));
        const text = ws.map(w => w.text).join(" ");
        const mm = cv.measureText(text);
        return {
          text, x: left, y: top, width: right - left, height: bottom - top,
          baselineEst: top + (mm.actualBoundingBoxAscent || 0),
          words: ws.map((w, i) => ({
            text: w.text, x: w.x, width: w.w,
            spaceAfter: i + 1 < ws.length ? ws[i + 1].x - (w.x + w.w) : 0,
          })),
        };
      }),
    });
    window.__nctLineBlocks.push(el);
  }
  return { viewport: { w: window.innerWidth, h: window.innerHeight }, blocks };
})()
"""


def chrome_lines(url, width, height):
    targets = http_json(CDP_HTTP + "/json/list")
    page = next((t for t in targets if t.get("type") == "page"), None)
    if page is None:
        raise RuntimeError("no page target in Chrome for Testing")
    cdp = Cdp(page["webSocketDebuggerUrl"])
    cdp.call("Page.enable")
    cdp.call("Runtime.enable")
    cdp.call("DOM.enable")
    cdp.call("CSS.enable")
    cdp.call("Emulation.setDeviceMetricsOverride",
             width=width, height=height, deviceScaleFactor=1, mobile=False)
    cdp.call("Page.navigate", url=url)
    cdp.wait_event("Page.loadEventFired", timeout=30)
    time.sleep(0.8)
    result = cdp.call("Runtime.evaluate", expression=LINES_JS, returnByValue=True)
    value = result["result"]["value"]
    # Actual typefaces used, per block: platform fonts with glyph shares.
    root = cdp.call("DOM.getDocument")["root"]["nodeId"]
    for i, block in enumerate(value["blocks"]):
        fonts = []
        try:
            obj = cdp.call("Runtime.evaluate",
                           expression=f"window.__nctLineBlocks[{i}]",
                           returnByValue=False)["result"]
            node_id = cdp.call("DOM.requestNode", objectId=obj["objectId"])["nodeId"]
            got = cdp.call("CSS.getPlatformFontsForNode", nodeId=node_id)
            total = sum(f.get("glyphCount", 0) for f in got.get("fonts", [])) or 1
            fonts = [{"family": f["familyName"],
                      "share": round(f.get("glyphCount", 0) / total, 3)}
                     for f in got.get("fonts", [])]
        except Exception as exc:  # fonts are diagnostic, not load-bearing
            block["fontError"] = str(exc)
        block["platformFonts"] = fonts
    return value["viewport"], value["blocks"]


# ---------------------------------------------------------------- analysis

def fmt(v, digits=1):
    return "?" if v is None else f"{v:.{digits}f}"


def words_of(line, side):
    """Uniform word list: [{text, width(word alone), spaceAfter}]."""
    if side == "nct":
        return [{"text": f["text"], "word": f["wordWidth"], "space": f["spaceAfter"],
                 "accounted": f["width"]} for f in line["fragments"]]
    return [{"text": w["text"], "word": w["width"], "space": w["spaceAfter"],
             "accounted": None} for w in line["words"]]


def measured_prefix(words, count):
    """Like-for-like measured width of the first `count` words including the
    spaces between them (not any trailing space after the last)."""
    total = 0.0
    for i in range(count):
        total += words[i]["word"]
        if i + 1 < count:
            total += words[i]["space"]
    return total


def analyze_block(nct, chrome):
    """Returns (report_lines, identical)."""
    out = []
    path = nct["path"]
    nt, ct = nct["typography"], chrome["typography"]
    out.append(f"BLOCK {path}")
    dwidth = chrome["contentWidth"] - nct["contentWidth"]
    out.append(f"  content width: NCT {fmt(nct['contentWidth'])}  Chrome {fmt(chrome['contentWidth'])}  (Δ {dwidth:+.1f})")
    nct_faces = sorted({f["resolvedFace"] for l in nct["lines"] for f in l["fragments"]})
    chrome_faces = chrome.get("platformFonts") or []
    chrome_face_text = ", ".join(f"{f['family']} ({f['share']:.0%})" for f in chrome_faces) or "?"
    out.append(f"  font: NCT {nt.get('fontFamily')} -> {', '.join(x for x in nct_faces if x)}"
               f" | Chrome {ct['fontFamily']} -> {chrome_face_text}")
    out.append(f"  size {nt.get('fontSize')} ({fmt(nt.get('fontSizePx'))}px) / {ct['fontSize']}   weight {nt.get('fontWeight')} / {ct['fontWeight']}"
               f"   style {nt.get('fontStyle')} / {ct['fontStyle']}"
               f"   line-height {nt.get('lineHeight')} ({fmt(nt.get('lineHeightPx'))}px) / {ct['lineHeight']}"
               f"   letter-spacing {nt.get('letterSpacing')} / {ct['letterSpacing']}"
               f"   word-spacing {nt.get('wordSpacing')} / {ct['wordSpacing']}")

    nlines, clines = nct["lines"], chrome["lines"]
    identical = len(nlines) == len(clines)
    for i in range(max(len(nlines), len(clines))):
        nl = nlines[i] if i < len(nlines) else None
        cl = clines[i] if i < len(clines) else None
        if nl and cl:
            same = nl["text"] == cl["text"]
            identical = identical and same
            nrem = nl["availableWidth"] - nl["width"]
            crem = (chrome["contentLeft"] + chrome["contentWidth"]) - (cl["x"] + cl["width"])
            out.append(f"  line {i}: {'same' if same else 'DIFF'}")
            out.append(f"    NCT    \"{nl['text']}\"  width {fmt(nl['width'])}  remaining {fmt(nrem)}  baseline {fmt(nl['baseline'])}")
            out.append(f"    Chrome \"{cl['text']}\"  width {fmt(cl['width'])}  remaining {fmt(crem)}  baseline(est) {fmt(cl['baselineEst'])}")
        else:
            identical = False
            side = "NCT" if nl else "Chrome"
            line = nl or cl
            out.append(f"  line {i}: only in {side}: \"{line['text']}\"")

    # ---- first differing line: the four-point diagnosis
    for i in range(min(len(nlines), len(clines))):
        nl, cl = nlines[i], clines[i]
        if nl["text"] == cl["text"]:
            continue
        nw, cw = words_of(nl, "nct"), words_of(cl, "chrome")
        # The break word: first word that is on this line in one browser
        # and starts the next line in the other.
        ntexts = [w["text"] for w in nw]
        ctexts = [w["text"] for w in cw]
        shared = 0
        while shared < min(len(ntexts), len(ctexts)) and ntexts[shared] == ctexts[shared]:
            shared += 1
        longer, shorter = (nw, cw) if len(ntexts) > len(ctexts) else (cw, nw)
        longer_side = "NCT" if len(ntexts) > len(ctexts) else "Chrome"
        if shared >= len(shorter):
            brk = longer[shared]
            brk_in_longer = True
        else:
            brk = None
            brk_in_longer = False
        out.append(f"  FIRST DIFFERENCE at line {i}: shared prefix is {shared} word(s)")
        if brk is not None:
            out.append(f"    break word: \"{brk['text']}\" — {longer_side} keeps it on line {i}, the other wraps it")
            nprefix = measured_prefix(nw, shared)
            cprefix = measured_prefix(cw, shared)
            out.append(f"    measured prefix through word {shared}: NCT {fmt(nprefix)}  Chrome {fmt(cprefix)}  (Δ {nprefix - cprefix:+.1f})")
            # The candidate word as each side accounts it. In NCT the word
            # starts the next line; its accounted width there includes the
            # trailing space its fragment was measured with. In Chrome it
            # sits on this line; its space is the gap before it.
            if longer_side == "Chrome":
                n_next = nlines[i + 1]["fragments"][0] if i + 1 < len(nlines) and nlines[i + 1]["fragments"] else None
                n_word = n_next["wordWidth"] if n_next else None
                n_space = nw[shared - 1]["space"] if shared > 0 else 0.0
                n_accounted = n_next["width"] if n_next else None
                n_hang = n_next["spaceAfter"] if n_next else 0.0
                c_word, c_space = cw[shared]["word"], cw[shared - 1]["space"] if shared > 0 else 0.0
            else:
                c_next = clines[i + 1]["words"][0] if i + 1 < len(clines) and clines[i + 1]["words"] else None
                c_word = c_next["width"] if c_next else None
                # The space before a word that starts Chrome's next line is
                # not a rendered gap on either line; use the block's space
                # advance as Chrome accounts it — but only when a space
                # actually separates the words (NCT's predecessor fragment
                # carries one); CJK character pairs have none.
                c_space = (chrome.get("spaceWidth") or 0.0) if shared > 0 and nw[shared - 1]["space"] > 0.05 else 0.0
                n_word, n_space = nw[shared]["word"], nw[shared - 1]["space"] if shared > 0 else 0.0
                n_accounted = nw[shared]["accounted"]
                n_hang = nw[shared]["space"]
            out.append(f"    break word measured: NCT word {fmt(n_word)} + preceding space {fmt(n_space)}"
                       f" | Chrome word {fmt(c_word)} + preceding space {fmt(c_space)}")
            # Decisions, in each engine's own accounting. Both engines let
            # a trailing space hang: NCT's LineBuilder test is the sum of
            # fragment widths (incl. internal trailing spaces) plus the
            # candidate's width WITHOUT its trailing space; Chrome's is
            # the rendered prefix + space + word.
            n_cand = sum(w["accounted"] for w in nw[:shared]) + (n_accounted or 0) - (n_hang or 0)
            c_cand = cprefix + (c_space or 0) + (c_word or 0)
            n_margin = nl["availableWidth"] - n_cand
            c_margin = chrome["contentWidth"] - c_cand
            out.append(f"    decision: NCT candidate {fmt(n_cand)} vs available {fmt(nl['availableWidth'])}"
                       f" -> {'fits' if n_cand <= nl['availableWidth'] else 'wraps'} (margin {n_margin:+.2f})")
            out.append(f"    decision: Chrome candidate {fmt(c_cand)} vs available {fmt(chrome['contentWidth'])}"
                       f" -> {'fits' if c_cand <= chrome['contentWidth'] else 'wraps'} (margin {c_margin:+.2f})")
            # Classification. A decision whose margin is under half a
            # pixel is a boundary case: the two text stacks round
            # advances differently below that scale, and either decision
            # is within measurement precision of the other engine.
            word_delta = abs(n_word - c_word) if n_word is not None and c_word is not None else 0.0
            if abs(dwidth) > 0.5:
                verdict = "available width differs"
            elif chrome_faces and nct_faces and chrome_faces[0]["family"] not in nct_faces \
                    and abs(nprefix - cprefix) <= DECISION_TOL and word_delta <= DECISION_TOL:
                # Faces differ but every advance agrees: the face choice is
                # the only difference on the table. (When advances differ,
                # the measurement verdicts below name the sharper cause;
                # the faces are still printed in the block header.)
                verdict = "different font or fallback"
            elif abs(nprefix - cprefix) <= DECISION_TOL and min(abs(n_margin), abs(c_margin)) <= 0.5:
                verdict = "boundary case: the deciding margin is under 0.5px — the wrap flips on sub-pixel rounding, not on a systematic difference"
            elif abs(nprefix - cprefix) > DECISION_TOL:
                verdict = "measurement difference in the shared prefix (shaping or spacing)"
            elif (n_word is not None and c_word is not None and abs(n_word - c_word) > DECISION_TOL) or \
                 (n_space is not None and c_space is not None and abs(n_space - c_space) > DECISION_TOL):
                verdict = "measurement difference in the break word or its space"
            else:
                verdict = "line-builder decision difference (measurements agree; the fit accounting differs)"
            out.append(f"    VERDICT: {verdict}")
        else:
            out.append(f"    words diverge mid-line at word {shared}: "
                       f"NCT \"{ntexts[shared] if shared < len(ntexts) else ''}\" vs Chrome \"{ctexts[shared] if shared < len(ctexts) else ''}\"")
            out.append("    VERDICT: different text content or segmentation (not a wrap decision)")
        break
    return out, identical


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("url")
    parser.add_argument("--all", action="store_true", help="analyze every block, not only differing ones")
    parser.add_argument("--json", help="write the raw collected data to this file")
    args = parser.parse_args()

    try:
        nct = nct_lines(args.url)
    except Exception as exc:
        print(f"nct side unreachable: {exc}")
        return 2
    viewport = nct.get("viewport") or {}
    width = int(viewport.get("width") or 1084)
    height = int(viewport.get("height") or 768)
    try:
        chrome_viewport, chrome_blocks = chrome_lines(args.url, width, height)
    except Exception as exc:
        print(f"chrome side unreachable: {exc}")
        return 2
    print(f"url: {args.url}")
    print(f"nct viewport: {width}x{height}  chrome innerWidth: {chrome_viewport['w']}")
    if abs(chrome_viewport["w"] - width) > 1:
        print("VIEWPORTS NOT COMPARABLE")
        return 2

    chrome_by_path = {b["path"]: b for b in chrome_blocks}
    if args.json:
        with open(args.json, "w", encoding="utf-8") as fh:
            json.dump({"nct": nct, "chrome": chrome_blocks}, fh, indent=1)

    all_identical = True
    shown = 0
    for block in nct["blocks"]:
        chrome = chrome_by_path.get(block["path"])
        if chrome is None:
            print(f"BLOCK {block['path']}: no Chrome counterpart")
            all_identical = False
            continue
        report, identical = analyze_block(block, chrome)
        all_identical = all_identical and identical
        if not identical or args.all:
            print("\n".join(report))
            print()
            shown += 1
    # The symmetric check: text blocks Chrome has that NCT produced no
    # lines for at all. Without this pass the tool only ever graded what
    # NCT emitted and could not see missing output (an element whose
    # text never laid out, or a layout path that records no lines).
    nct_paths = {b["path"] for b in nct["blocks"]}
    chrome_only = 0
    for block in chrome_blocks:
        if block["path"] in nct_paths:
            continue
        chrome_only += 1
        all_identical = False
        first_line = block["lines"][0]["text"] if block["lines"] else ""
        print(f"BLOCK {block['path']}: only in Chrome — NCT produced no lines for this text block")
        print(f"  Chrome line 0: \"{first_line}\"  ({len(block['lines'])} line(s), content width {fmt(block['contentWidth'])})")
        print()
    matched = sum(1 for b in nct["blocks"] if b["path"] in chrome_by_path)
    print(f"blocks compared: {matched}  differing shown: {shown}  chrome-only: {chrome_only}")
    print("all blocks wrap identically" if all_identical else "wrap differences found")
    return 0 if all_identical else 1


if __name__ == "__main__":
    sys.exit(main())
