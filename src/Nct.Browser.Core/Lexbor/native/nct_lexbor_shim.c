/*
 * nct_lexbor_shim.c — a flat event-stream API over the lexbor HTML parser.
 *
 * Compiled together with the lexbor single-file amalgamation (lexbor_html.h,
 * generated from lexbor v2.7.0, modules=html, port=windows_nt) into
 * nctlexbor.dll. The managed side receives only parse events and
 * NUL-terminated UTF-8 strings that stay valid for the duration of each
 * callback; no lexbor pointers or ownership escape the DLL.
 *
 * Events: 1 element, 2 template element, 3 text, 4 comment, 5 doctype,
 * 6 end element, 7 document compatibility mode (nct_parse_html only,
 * emitted before the walk; the mode rides in the namespace slot:
 * 0 no-quirks, 1 quirks, 2 limited-quirks, lexbor's own determination
 * from the doctype, tokenizer force-quirks included). Attribute
 * callbacks fire immediately after their element
 * event, before any child events. A callback returning nonzero aborts the
 * walk. Namespace codes: 1 HTML, 2 SVG, 3 MathML, 0 other/none.
 */
#include <string.h>
#include <stdlib.h>

/* Keep windows.h lean inside the amalgamation's windows port: the full header
 * pulls in rpc.h, whose '#define interface struct' (mingw) breaks lexbor code
 * that uses 'interface' as a parameter name. */
#define WIN32_LEAN_AND_MEAN 1
#include "lexbor_html.h"

typedef int (*nct_event_cb)(void *ctx, int kind, const char *name, int ns, const char *text);
typedef int (*nct_attr_cb)(void *ctx, const char *name, const char *value);

/* Scratch buffers for NUL-terminated copies of lexbor's length-delimited
 * strings. Two buffers so an attribute name and value can be live together. */
static char *nct_scratch_a = NULL;
static size_t nct_scratch_a_cap = 0;
static char *nct_scratch_b = NULL;
static size_t nct_scratch_b_cap = 0;

static const char *nct_cstr(char **buffer, size_t *cap, const lxb_char_t *data, size_t length)
{
    if (data == NULL) return "";
    if (length + 1 > *cap) {
        char *grown = (char *) realloc(*buffer, length + 1);
        if (grown == NULL) return "";
        *buffer = grown;
        *cap = length + 1;
    }
    memcpy(*buffer, data, length);
    (*buffer)[length] = '\0';
    return *buffer;
}

static int nct_ns_code(uintptr_t ns)
{
    if (ns == LXB_NS_HTML) return 1;
    if (ns == LXB_NS_SVG) return 2;
    if (ns == LXB_NS_MATH) return 3;
    return 0;
}

static int nct_walk(lxb_dom_node_t *node, nct_event_cb on_event, nct_attr_cb on_attr, void *ctx, int depth)
{
    if (depth > 4096) return 4;
    for (lxb_dom_node_t *child = node->first_child; child != NULL; child = child->next) {
        int rc;
        switch (child->type) {
        case LXB_DOM_NODE_TYPE_ELEMENT: {
            lxb_dom_element_t *element = (lxb_dom_element_t *) child;
            int is_template = child->local_name == LXB_TAG_TEMPLATE && child->ns == LXB_NS_HTML;
            size_t name_length = 0;
            const lxb_char_t *name = lxb_dom_element_tag_name(element, &name_length);
            if (on_event(ctx, is_template ? 2 : 1,
                         nct_cstr(&nct_scratch_a, &nct_scratch_a_cap, name, name_length),
                         nct_ns_code(child->ns), NULL)) return 3;
            for (lxb_dom_attr_t *attr = lxb_dom_element_first_attribute(element);
                 attr != NULL; attr = lxb_dom_element_next_attribute(attr)) {
                size_t attr_name_length = 0, attr_value_length = 0;
                const lxb_char_t *attr_name = lxb_dom_attr_qualified_name(attr, &attr_name_length);
                const lxb_char_t *attr_value = lxb_dom_attr_value(attr, &attr_value_length);
                if (on_attr(ctx,
                            nct_cstr(&nct_scratch_a, &nct_scratch_a_cap, attr_name, attr_name_length),
                            nct_cstr(&nct_scratch_b, &nct_scratch_b_cap, attr_value, attr_value_length))) return 3;
            }
            if (is_template) {
                /* Template content lives in a separate fragment in
                 * lexbor, not in this element's child list. Walk the
                 * fragment as the element's children so the managed
                 * builder nests the contents under the template
                 * event; the import then routes them into the
                 * template's inert contents fragment (they are NOT
                 * ordinary children on the managed side either). */
                lxb_html_template_element_t *tpl = (lxb_html_template_element_t *) element;
                if (tpl->content != NULL) {
                    rc = nct_walk((lxb_dom_node_t *) tpl->content, on_event, on_attr, ctx, depth + 1);
                    if (rc != 0) return rc;
                }
            } else {
                rc = nct_walk(child, on_event, on_attr, ctx, depth + 1);
                if (rc != 0) return rc;
            }
            if (on_event(ctx, 6, NULL, 0, NULL)) return 3;
            break;
        }
        case LXB_DOM_NODE_TYPE_TEXT:
        case LXB_DOM_NODE_TYPE_CDATA_SECTION: {
            lxb_dom_character_data_t *data = (lxb_dom_character_data_t *) child;
            if (on_event(ctx, 3, NULL, 0,
                         nct_cstr(&nct_scratch_a, &nct_scratch_a_cap, data->data.data, data->data.length))) return 3;
            break;
        }
        case LXB_DOM_NODE_TYPE_COMMENT: {
            lxb_dom_character_data_t *data = (lxb_dom_character_data_t *) child;
            if (on_event(ctx, 4, NULL, 0,
                         nct_cstr(&nct_scratch_a, &nct_scratch_a_cap, data->data.data, data->data.length))) return 3;
            break;
        }
        case LXB_DOM_NODE_TYPE_DOCUMENT_TYPE:
            if (on_event(ctx, 5, NULL, 0, NULL)) return 3;
            break;
        default:
            /* Other kinds are not produced in a parsed document's child lists;
             * walk through defensively so nothing is silently dropped. */
            rc = nct_walk(child, on_event, on_attr, ctx, depth + 1);
            if (rc != 0) return rc;
            break;
        }
    }
    return 0;
}

__declspec(dllexport) int nct_parse_html(const unsigned char *data, size_t length,
                                         nct_event_cb on_event, nct_attr_cb on_attr, void *ctx)
{
    if (data == NULL || on_event == NULL || on_attr == NULL) return 1;
    lxb_html_document_t *document = lxb_html_document_create();
    if (document == NULL) return 1;
    /* NCT always runs scripts: with scripting enabled the tokenizer
     * treats <noscript> contents as inert text, per the HTML parsing
     * rules, instead of live elements. */
    lxb_dom_document_scripting_set(lxb_dom_interface_document(document), true);
    lxb_status_t status = lxb_html_document_parse(document, data, length);
    if (status != LXB_STATUS_OK) {
        lxb_html_document_destroy(document);
        return 2;
    }
    if (on_event(ctx, 7, NULL,
                 (int) lxb_dom_interface_document(document)->compat_mode, NULL)) {
        lxb_html_document_destroy(document);
        return 3;
    }
    int rc = nct_walk(lxb_dom_interface_node(document), on_event, on_attr, ctx, 0);
    lxb_html_document_destroy(document);
    return rc;
}

/*
 * Fragment parsing for insertAdjacentHTML: parses html in the context of
 * an element with the given tag name (the HTML fragment algorithm) and
 * walks the resulting fragment's children through the same event stream
 * as nct_parse_html. The context element is created detached in a
 * throwaway document; only its tag/namespace steer the parse.
 */
/* Streaming import sessions (Stage 4 Step 3): a stateful chunk feed over
 * one live document, with a synchronous script-boundary callback fired by
 * lexbor when a script element closes, plus a snapshot walk of the live
 * tree and structural edits for managed mirror reconciliation.
 *
 * Contract rules enforced here: callbacks fire synchronously inside
 * nct_stream_feed and the driver must return from the callback before
 * submitting more bytes — a reentrant feed on the same session is
 * rejected. The driver (not this shim) owns segmentation: it must never
 * submit bytes past an unhandled script boundary in one feed. Node
 * identities are opaque lexbor pointers, stable for the session; no
 * lexbor pointer escapes except through these session handles, which
 * the managed driver must dispose. The one-shot entries above are
 * unchanged; this session API is additive. */
typedef int (*nct_stream_script_cb)(void *ctx, uintptr_t node);
typedef int (*nct_stream_node_cb)(void *ctx, uintptr_t id, uintptr_t parent, int kind, const char *name, const char *text, int ns);
typedef int (*nct_stream_attr_cb)(void *ctx, uintptr_t id, const char *name, const char *value);

typedef struct {
    lxb_html_document_t *document;
    nct_stream_script_cb script_cb;
    void *script_ctx;
    int feeding;
} nct_stream_session;

static int nct_stream_session_count = 0;
static int nct_stream_document_count = 0;

/* Current feeding session for callback routing; at most one feed is
 * active per thread of control by the driver contract. */
nct_stream_session *nct_stream_current = NULL;

static lxb_status_t nct_stream_on_script(lxb_html_tree_t *tree, lxb_dom_node_t *node)
{
    (void) tree;
    /* The driver sequences scripts after the feed returns; the callback
     * only records the boundary. Returning an error would abort the
     * chunk with the tail consumed, which the driver cannot resume. */
    if (nct_stream_current == NULL || nct_stream_current->script_cb == NULL) return LXB_STATUS_ERROR;
    return nct_stream_current->script_cb(nct_stream_current->script_ctx, (uintptr_t) node)
        ? LXB_STATUS_ERROR : LXB_STATUS_OK;
}

static const lxb_html_document_parse_cb_t nct_stream_parse_cbs = { nct_stream_on_script, NULL };

__declspec(dllexport) void *nct_stream_begin(nct_stream_script_cb cb, void *ctx)
{
    nct_stream_session *s;
    if (cb == NULL) return NULL;
    s = (nct_stream_session *) calloc(1, sizeof(*s));
    if (s == NULL) return NULL;
    s->document = lxb_html_document_create();
    if (s->document == NULL) { free(s); return NULL; }
    nct_stream_document_count++;
    lxb_dom_document_scripting_set(lxb_dom_interface_document(s->document), true);
    s->script_cb = cb;
    s->script_ctx = ctx;
    lxb_html_document_parse_cb_set(s->document, &nct_stream_parse_cbs);
    if (lxb_html_document_parse_chunk_begin(s->document) != LXB_STATUS_OK) {
        lxb_html_document_destroy(s->document);
        nct_stream_document_count--;
        free(s);
        return NULL;
    }
    nct_stream_session_count++;
    return s;
}

__declspec(dllexport) int nct_stream_feed(void *handle, const unsigned char *data, size_t length)
{
    nct_stream_session *s = (nct_stream_session *) handle;
    lxb_status_t status;
    if (s == NULL || s->document == NULL || s->feeding || nct_stream_current != NULL) return -1;
    s->feeding = 1;
    nct_stream_current = s;
    status = lxb_html_document_parse_chunk(s->document, data, length);
    nct_stream_current = NULL;
    s->feeding = 0;
    return (int) status;
}

static int nct_stream_walk(lxb_dom_node_t *parent, nct_stream_node_cb node_cb, nct_stream_attr_cb attr_cb, void *ctx)
{
    for (lxb_dom_node_t *child = parent->first_child; child != NULL; child = child->next) {
        if (child->type == LXB_DOM_NODE_TYPE_ELEMENT) {
            lxb_dom_element_t *el = (lxb_dom_element_t *) child;
            size_t len = 0;
            const lxb_char_t *name = lxb_dom_element_tag_name(el, &len);
            int is_template = child->local_name == LXB_TAG_TEMPLATE && child->ns == LXB_NS_HTML;
            if (node_cb(ctx, (uintptr_t) child, (uintptr_t) parent, is_template ? 2 : 1,
                        nct_cstr(&nct_scratch_a, &nct_scratch_a_cap, name, len), NULL,
                        nct_ns_code(child->ns))) return 1;
            for (lxb_dom_attr_t *a = lxb_dom_element_first_attribute(el); a != NULL;
                 a = lxb_dom_element_next_attribute(a)) {
                size_t nl = 0, vl = 0;
                const lxb_char_t *n = lxb_dom_attr_qualified_name(a, &nl);
                const lxb_char_t *v = lxb_dom_attr_value(a, &vl);
                if (attr_cb(ctx, (uintptr_t) child,
                            nct_cstr(&nct_scratch_a, &nct_scratch_a_cap, n, nl),
                            nct_cstr(&nct_scratch_b, &nct_scratch_b_cap, v, vl))) return 1;
            }
            if (is_template) {
                lxb_html_template_element_t *tpl = (lxb_html_template_element_t *) el;
                if (tpl->content != NULL) {
                    if (node_cb(ctx, (uintptr_t) tpl->content, (uintptr_t) child, 11,
                                "#template-content", NULL, 0)) return 1;
                    if (nct_stream_walk((lxb_dom_node_t *) tpl->content, node_cb, attr_cb, ctx)) return 1;
                }
            } else if (nct_stream_walk(child, node_cb, attr_cb, ctx)) return 1;
        } else if (child->type == LXB_DOM_NODE_TYPE_TEXT || child->type == LXB_DOM_NODE_TYPE_CDATA_SECTION) {
            lxb_dom_character_data_t *d = (lxb_dom_character_data_t *) child;
            if (node_cb(ctx, (uintptr_t) child, (uintptr_t) parent, 3, NULL,
                        nct_cstr(&nct_scratch_a, &nct_scratch_a_cap, d->data.data, d->data.length), 0)) return 1;
        } else if (child->type == LXB_DOM_NODE_TYPE_COMMENT) {
            lxb_dom_character_data_t *d = (lxb_dom_character_data_t *) child;
            if (node_cb(ctx, (uintptr_t) child, (uintptr_t) parent, 4, NULL,
                        nct_cstr(&nct_scratch_a, &nct_scratch_a_cap, d->data.data, d->data.length), 0)) return 1;
        } else if (child->type == LXB_DOM_NODE_TYPE_DOCUMENT_TYPE) {
            if (node_cb(ctx, (uintptr_t) child, (uintptr_t) parent, 5, NULL, NULL, 0)) return 1;
        }
    }
    return 0;
}

__declspec(dllexport) int nct_stream_snapshot(void *handle, nct_stream_node_cb node_cb, nct_stream_attr_cb attr_cb, void *ctx)
{
    nct_stream_session *s = (nct_stream_session *) handle;
    lxb_dom_node_t *root;
    if (s == NULL || s->document == NULL || node_cb == NULL || attr_cb == NULL) return -1;
    if (s->feeding || nct_stream_current != NULL) return -1;
    root = lxb_dom_interface_node(s->document);
    if (node_cb(ctx, (uintptr_t) root, 0, 0, "#document", NULL, 0)) return 1;
    return nct_stream_walk(root, node_cb, attr_cb, ctx);
}

__declspec(dllexport) int nct_stream_set_attribute(uintptr_t node, const char *name, const char *value)
{
    lxb_dom_element_t *el;
    if (node == 0 || name == NULL || value == NULL) return 1;
    el = (lxb_dom_element_t *) node;
    return lxb_dom_element_set_attribute(el, (const lxb_char_t *) name, strlen(name),
                                         (const lxb_char_t *) value, strlen(value)) ? 0 : 1;
}

__declspec(dllexport) int nct_stream_move_before(uintptr_t node, uintptr_t target)
{
    if (node == 0 || target == 0 || node == target) return 1;
    lxb_dom_node_remove((lxb_dom_node_t *) node);
    lxb_dom_node_insert_before((lxb_dom_node_t *) target, (lxb_dom_node_t *) node);
    return 0;
}

__declspec(dllexport) int nct_stream_compat_mode(void *handle)
{
    nct_stream_session *s = (nct_stream_session *) handle;
    if (s == NULL || s->document == NULL) return -1;
    return (int) lxb_dom_interface_document(s->document)->compat_mode;
}

__declspec(dllexport) int nct_stream_finish(void *handle)
{
    nct_stream_session *s = (nct_stream_session *) handle;
    if (s == NULL || s->document == NULL) return -1;
    if (s->feeding || nct_stream_current != NULL) return -1;
    return (int) lxb_html_document_parse_chunk_end(s->document);
}

__declspec(dllexport) void nct_stream_dispose(void *handle)
{
    nct_stream_session *s = (nct_stream_session *) handle;
    if (s == NULL) return;
    if (s->document != NULL) { lxb_html_document_destroy(s->document); nct_stream_document_count--; }
    free(s);
    nct_stream_session_count--;
}

__declspec(dllexport) int nct_stream_live_sessions(void) { return nct_stream_session_count; }
__declspec(dllexport) int nct_stream_live_documents(void) { return nct_stream_document_count; }

__declspec(dllexport) int nct_parse_fragment(const unsigned char *data, size_t length,
                                             const char *context_tag,
                                             nct_event_cb on_event, nct_attr_cb on_attr, void *ctx)
{
    if (data == NULL || context_tag == NULL || on_event == NULL || on_attr == NULL) return 1;
    lxb_html_document_t *document = lxb_html_document_create();
    if (document == NULL) return 1;
    lxb_dom_document_scripting_set(lxb_dom_interface_document(document), true);
    lxb_dom_element_t *context = lxb_dom_document_create_element(
        lxb_dom_interface_document(document),
        (const lxb_char_t *) context_tag, strlen(context_tag), NULL);
    if (context == NULL) {
        lxb_html_document_destroy(document);
        return 1;
    }
    lxb_dom_node_t *fragment = lxb_html_document_parse_fragment(document, context, data, length);
    if (fragment == NULL) {
        lxb_html_document_destroy(document);
        return 2;
    }
    int rc = nct_walk(fragment, on_event, on_attr, ctx, 0);
    lxb_html_document_destroy(document);
    return rc;
}
