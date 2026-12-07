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
