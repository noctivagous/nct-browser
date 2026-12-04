// capture-layout.js — standalone in-page layout capture for the
// --chrome-layout / --layout-compare headless flags.
//
// Originally extracted verbatim (functions captureLayout, cssPath,
// readSourceLoc and the LAYOUT_STYLES table) from the AI Live
// Editor's page bridge, src/vite-plugin/client/page-bridge.js (the
// same capture the editor's layout tooling consumes; its output
// shape is the schemaVersion-2 layout snapshot also produced by
// src/layout/layoutSnapshot.ts). The headless tooling has since
// FORKED the capture with measurement extensions the editor does
// not need; the base enumeration (stableId rule, positive-area
// filter, document coordinates) is unchanged:
//
//   - layoutRect: each element ALSO reports its untransformed
//     layout border box, reconstructed from the offsetParent chain
//     (offsetLeft/Top accumulate layout space, scroll- and
//     transform-independent; each offsetParent contributes its
//     clientLeft/Top because offsets are measured from the
//     parent's padding box). This is the category the NCT side's
//     fragment BorderBox union measures, so the two engines'
//     layout boxes compare like with like; `rect` remains the
//     transformed client bounds (getBoundingClientRect), the
//     category the NCT side derives from its composed transform
//     map. Elements whose chain cannot be resolved to the
//     document root (SVG elements, fixed-position subtrees) carry
//     no layoutRect rather than a wrong one.
//   - page.layoutViewport: the EFFECTIVE layout viewport
//     (documentElement.clientWidth/Height), which differs from
//     window.innerWidth/Height when a classic scrollbar reserves
//     space; page.title and page.userAgent record the served
//     state the capture was taken from.
//   - the element cap is a caller parameter up to 1,000,000 (the
//     editor's 2,000 cap made whole-page certification captures
//     silently partial), and `truncated` is honest: it is set
//     only when a positive-area element was actually omitted.
//
// The file is a single function expression: evaluate it with a
// payload object ({maxTotal, coordinateSpace,
// includeComputedStyles, includeTextSnippets, scopeSelector,
// selectors}) and it returns the capture object.
(function (payload) {
  payload = payload || {};
function readSourceLoc(el) {
  try {
    const n = el && typeof el.closest === 'function' ? el.closest('[data-ai-loc]') : null
    const raw = n && n.getAttribute ? n.getAttribute('data-ai-loc') : null
    if (!raw) return undefined
    const i = String(raw).lastIndexOf(':')
    if (i < 0) return { file: String(raw) }
    const line = Number(String(raw).slice(i + 1))
    return { file: String(raw).slice(0, i), line: Number.isFinite(line) && line > 0 ? line : undefined }
  } catch { return undefined }
}

const LAYOUT_STYLES = [
  'display', 'position', 'top', 'right', 'bottom', 'left', 'z-index',
  'flex-direction', 'flex-wrap', 'flex', 'flex-grow', 'flex-shrink',
  'grid-template-columns', 'grid-template-rows', 'justify-content', 'align-items',
  'width', 'height', 'min-width', 'min-height', 'max-width', 'max-height',
  'margin-top', 'margin-right', 'margin-bottom', 'margin-left',
  'padding-top', 'padding-right', 'padding-bottom', 'padding-left',
  'overflow', 'overflow-x', 'overflow-y', 'box-sizing', 'gap',
]

// The untransformed layout border box in document coordinates,
// or undefined when the offsetParent chain does not resolve to
// the document root (fixed-position subtrees, SVG content).
function layoutRectOf(el) {
  // Fragmented elements (a multiline inline has one client rect
  // per line box) have no single offset box: the offset
  // properties describe the first fragment, not the union.
  // Omit the layout rect for them - never approximate it; the
  // client-bounds category still covers the element.
  if (el.getClientRects().length !== 1) return undefined
  if (typeof el.offsetLeft !== 'number' || typeof el.offsetWidth !== 'number') return undefined
  let x = el.offsetLeft, y = el.offsetTop, n = el, hops = 0
  while (hops++ < 64) {
    const op = n.offsetParent
    if (!op) {
      if (n === document.body || n === document.documentElement) {
        const w = el.offsetWidth, h = el.offsetHeight
        return { x, y, width: w, height: h, left: x, top: y, right: x + w, bottom: y + h }
      }
      return undefined
    }
    if (typeof op.offsetLeft !== 'number' || typeof op.clientLeft !== 'number') return undefined
    x += op.clientLeft + op.offsetLeft
    y += op.clientTop + op.offsetTop
    n = op
  }
  return undefined
}

function captureLayout(payload) {
  const t0 = Date.now()
  const maxTotal = Math.max(1, Math.min(1000000, Number(payload.maxTotal || payload.maxElements || 300)))
  const includeText = Boolean(payload.includeTextSnippets)
  const textMax = Number(payload.textSnippetMaxLength || 80)
  const coord = payload.coordinateSpace === 'document' ? 'document' : 'viewport'
  const includeStyles = payload.includeComputedStyles !== false
  const scopeRoot = payload.scopeSelector
    ? document.querySelector(payload.scopeSelector) || document.documentElement
    : document.documentElement
  let nodes = []
  if (payload.selectors && payload.selectors.length) {
    for (const sel of payload.selectors) {
      try { nodes.push(...scopeRoot.querySelectorAll(sel)) } catch { /* bad selector */ }
    }
  } else {
    nodes = [...scopeRoot.querySelectorAll('*')]
  }
  const scrollX = window.scrollX || 0
  const scrollY = window.scrollY || 0
  const elements = []
  const seen = new Set()
  let truncated = false
  for (let i = 0; i < nodes.length; i++) {
    const el = nodes[i]
    if (!(el instanceof Element) || seen.has(el)) continue
    seen.add(el)
    const r = el.getBoundingClientRect()
    if (!Number.isFinite(r.x) || r.width <= 0 || r.height <= 0) continue
    if (elements.length >= maxTotal) { truncated = true; break }
    const x = coord === 'document' ? r.x + scrollX : r.x
    const y = coord === 'document' ? r.y + scrollY : r.y
    const id = el.id || undefined
    const classList = el.className && typeof el.className === 'string'
      ? el.className.split(/\s+/).filter(Boolean).slice(0, 8)
      : undefined
    let textSnippet
    if (includeText) {
      const t = (el.textContent || '').trim().replace(/\s+/g, ' ')
      if (t) textSnippet = t.slice(0, textMax)
    }
    let computedStyles
    if (includeStyles) {
      const cs = getComputedStyle(el)
      computedStyles = {}
      for (const k of LAYOUT_STYLES) computedStyles[k] = cs.getPropertyValue(k)
    }
    const parent = el.parentElement
    const sourceLoc = readSourceLoc(el)
    elements.push({
      tagName: el.tagName,
      id,
      classList,
      textSnippet,
      rect: { x, y, width: r.width, height: r.height, left: x, top: y, right: x + r.width, bottom: y + r.height },
      layoutRect: coord === 'document' ? layoutRectOf(el) : undefined,
      computedStyles,
      stableId: id ? `id:${id}` : `path:${cssPath(el)}`,
      parentStableId: parent ? (parent.id ? `id:${parent.id}` : `path:${cssPath(parent)}`) : undefined,
      ...(sourceLoc ? { sourceLoc } : null),
    })
  }
  const de = document.documentElement
  // Frame accommodation (schema design, phase 1): embedding
  // elements are captured in `elements` like everything else;
  // this index names them and states plainly that frame
  // INTERNALS are not captured by this version - a comparison
  // report must never silently imply frame coverage.
  const frames = []
  for (const f of document.querySelectorAll('iframe, frame')) {
    frames.push({
      element: f.id ? `id:${f.id}` : `path:${cssPath(f)}`,
      src: f.getAttribute('src'),
      internalsCaptured: false,
    })
  }
  return {
    ok: true,
    schemaVersion: 2,
    coordinateSpace: coord,
    page: {
      url: location.href,
      title: document.title,
      userAgent: navigator.userAgent,
      viewport: { width: window.innerWidth, height: window.innerHeight, devicePixelRatio: window.devicePixelRatio },
      layoutViewport: de ? { width: de.clientWidth, height: de.clientHeight } : undefined,
      scroll: { x: scrollX, y: scrollY },
    },
    computedStyleWhitelist: includeStyles ? LAYOUT_STYLES : [],
    treeScope: 'light-dom',
    frames,
    coverage: { documentsCaptured: 1, frameInternalsCaptured: false },
    elements,
    truncated,
    elapsedMs: Date.now() - t0,
  }
}

function cssPath(el) {
  const parts = []
  let n = el
  while (n && n.nodeType === 1 && parts.length < 8) {
    if (n.id) {
      parts.unshift('#' + n.id)
      break
    }
    const tag = n.tagName.toLowerCase()
    const parent = n.parentElement
    if (!parent) {
      parts.unshift(tag)
      break
    }
    const same = [...parent.children].filter((c) => c.tagName === n.tagName)
    const idx = same.indexOf(n) + 1
    parts.unshift(same.length > 1 ? `${tag}:nth-of-type(${idx})` : tag)
    n = parent
  }
  return parts.join('>')
}
  return captureLayout(payload);
})
