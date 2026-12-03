// capture-layout.js — standalone in-page layout capture for the
// --chrome-layout / --layout-compare headless flags.
//
// Extracted verbatim (functions captureLayout, cssPath,
// readSourceLoc and the LAYOUT_STYLES table) from the AI Live
// Editor's page bridge, src/vite-plugin/client/page-bridge.js
// (the same capture the editor's layout tooling consumes; its
// output shape is the schemaVersion-2 layout snapshot also
// produced by src/layout/layoutSnapshot.ts). Extracted so Chrome
// for Testing can be loaded with the editor's own capture code
// and both browsers report layout in the same format. The file is
// a single function expression: evaluate it with a payload object
// ({maxTotal, coordinateSpace, includeComputedStyles,
// includeTextSnippets, scopeSelector, selectors}) and it returns
// the capture object.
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
function captureLayout(payload) {
  const t0 = Date.now()
  const maxTotal = Math.max(1, Math.min(2000, Number(payload.maxTotal || payload.maxElements || 300)))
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
  for (let i = 0; i < nodes.length && elements.length < maxTotal; i++) {
    const el = nodes[i]
    if (!(el instanceof Element) || seen.has(el)) continue
    seen.add(el)
    const r = el.getBoundingClientRect()
    if (!Number.isFinite(r.x) || r.width <= 0 || r.height <= 0) continue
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
      computedStyles,
      stableId: id ? `id:${id}` : `path:${cssPath(el)}`,
      parentStableId: parent ? (parent.id ? `id:${parent.id}` : `path:${cssPath(parent)}`) : undefined,
      ...(sourceLoc ? { sourceLoc } : null),
    })
  }
  return {
    ok: true,
    schemaVersion: 2,
    coordinateSpace: coord,
    page: {
      url: location.href,
      viewport: { width: window.innerWidth, height: window.innerHeight, devicePixelRatio: window.devicePixelRatio },
      scroll: { x: scrollX, y: scrollY },
    },
    computedStyleWhitelist: includeStyles ? LAYOUT_STYLES : [],
    elements,
    truncated: nodes.length > maxTotal,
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
