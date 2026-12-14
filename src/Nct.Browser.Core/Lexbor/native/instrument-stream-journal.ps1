param(
    [Parameter(Mandatory=$true)][string]$InputHeader,
    [Parameter(Mandatory=$true)][string]$OutputHeader
)
$ErrorActionPreference = 'Stop'

# The native journal depends on exact parser mutation sites. Refuse to
# build against a different amalgamation or an unexpectedly changed site.
$expected = '1A64E4066FC937E6D16568B796B49F2C4EA6D4C1D80E4110689A36A85870A1A6'
if ((Get-FileHash -LiteralPath $InputHeader -Algorithm SHA256).Hash -ne $expected) {
    throw 'Lexbor amalgamation hash differs from the journal instrumented v2.7.0 input.'
}
$source = [IO.File]::ReadAllText($InputHeader).Replace("`r`n", "`n")
function Replace-Once([string]$needle, [string]$replacement) {
    $count = [regex]::Matches($script:source, [regex]::Escape($needle)).Count
    if ($count -ne 1) { throw "Lexbor journal hook expected one site, found $count`: $needle" }
    $script:source = $script:source.Replace($needle, $replacement)
}
function Add-EntryHook([string]$signature, [string]$call) {
    $needle = $signature + "`n{"
    Replace-Once $needle ($needle + "`n    " + $call)
}

# kind 1: insert/move; 2: removal; 3: attributes; 4: text;
# 5: destroyed identity; 6: newly created identity; 7: attribute removal.
# Hook before edits so removal and insert-after retain their old neighbours.
Add-EntryHook 'lxb_dom_node_insert_child_wo_events(lxb_dom_node_t *to, lxb_dom_node_t *node)' 'nct_stream_capture(1, node, to, NULL);'
Add-EntryHook 'lxb_dom_node_insert_before_wo_events(lxb_dom_node_t *to, lxb_dom_node_t *node)' 'nct_stream_capture(1, node, to->parent, to);'
Add-EntryHook 'lxb_dom_node_insert_after_wo_events(lxb_dom_node_t *to, lxb_dom_node_t *node)' 'nct_stream_capture(1, node, to->parent, to->next);'
Add-EntryHook 'lxb_dom_node_remove_wo_events(lxb_dom_node_t *node)' 'nct_stream_capture(2, node, node->parent, node->next);'
Add-EntryHook 'lxb_dom_element_attr_remove(lxb_dom_element_t *element, lxb_dom_attr_t *attr)' 'nct_stream_capture(7, element, NULL, attr);'
$attrAttached = "done:`n`n    attr->owner = element;"
Replace-Once $attrAttached ($attrAttached + "`n    nct_stream_capture(3, element, NULL, attr);")
Add-EntryHook 'lxb_dom_node_interface_destroy(lxb_dom_node_t *node)' 'nct_stream_capture(5, node, node->parent, NULL);'
$created = "    node->local_name = tag_id;`n    node->ns = ns;`n`n    return node;"
$withCreated = @'
    node->local_name = tag_id;
    node->ns = ns;
    nct_stream_capture(6, node, NULL, NULL);
    if (tag_id == LXB_TAG_TEMPLATE && ns == LXB_NS_HTML) {
        lxb_html_template_element_t *tpl = (lxb_html_template_element_t *) node;
        if (tpl->content != NULL) nct_stream_capture(6, tpl->content, node, NULL);
    }

    return node;
'@
Replace-Once $created $withCreated.Replace("`r`n", "`n")
$textAppend = "        data = lexbor_str_append(&chrs->data, tree->document->dom_document.text,`n                                 str->data, str->length);"
Replace-Once $textAppend ("        nct_stream_capture(4, chrs, NULL, str);`n" + $textAppend)
$source += "`n#define NCT_STREAM_JOURNAL_INSTRUMENTED 1`n"
[IO.File]::WriteAllText($OutputHeader, $source, [Text.UTF8Encoding]::new($false))
