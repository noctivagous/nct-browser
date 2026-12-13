namespace Nct.Browser.Core.JavaScript;

/// <summary>Q2 allowlist plus the Q1 pre-pass home. The allowlist is
/// evidence, not aspiration: every entry pairs a WebGL registry name
/// with the GL extension token the staged ANGLE build genuinely
/// reports (Phase 1 stop-report 3a, 117-entry string). enablement is
/// the intersection of this table with a live backend re-query, never
/// the table alone. Matching is ASCII case-insensitive per spec.
/// The Q1 managed pre-pass for the B5/C4 WebGL-difference rules grows
/// here with the shader and texture groups (B3e/B3d); the B3a rules
/// already live beside their bindings methods.</summary>
public static class WebGlValidation
{
    /// <summary>One v1 allowlist row: the name the page asks for and
    /// the GL token that must be present in the live context string.</summary>
    public sealed record class AllowEntry(string RegistryName, string EvidenceToken);

    /// <summary>The 14 extensions the 2.0 spec promotes to core.
    /// In a webgl2 context getExtension answers null for these: the
    /// functionality is core, and the Q2 allowlist rows that name
    /// them stay 1.0-only enablement.</summary>
    public static readonly System.Collections.Generic.HashSet<string> PromotedToCore2 =
        new([
            "ANGLE_instanced_arrays", "EXT_blend_minmax", "EXT_frag_depth",
            "EXT_shader_texture_lod", "EXT_sRGB", "OES_element_index_uint",
            "OES_fbo_render_mipmap", "OES_standard_derivatives",
            "OES_texture_float", "OES_texture_half_float",
            "OES_texture_half_float_linear", "OES_vertex_array_object",
            "WEBGL_depth_texture", "WEBGL_draw_buffers",
        ], System.StringComparer.Ordinal);

    /// <summary>The v1 allowlist, WEBGL_lose_context first per the
    /// commission. WEBGL_depth_texture and WEBGL_draw_buffers ride on
    /// their ANGLE-side functionality tokens, verified present in the
    /// recorded string; compressed-texture formats stay out until a
    /// compressed-texture extension is proven the same way.</summary>
    public static readonly AllowEntry[] Allowlist =
    [
        new("WEBGL_lose_context", "GL_CHROMIUM_lose_context"),
        new("OES_texture_float", "GL_OES_texture_float"),
        new("OES_texture_float_linear", "GL_OES_texture_float_linear"),
        new("OES_texture_half_float", "GL_OES_texture_half_float"),
        new("OES_texture_half_float_linear", "GL_OES_texture_half_float_linear"),
        new("OES_standard_derivatives", "GL_OES_standard_derivatives"),
        new("OES_element_index_uint", "GL_OES_element_index_uint"),
        new("OES_vertex_array_object", "GL_OES_vertex_array_object"),
        new("OES_fbo_render_mipmap", "GL_OES_fbo_render_mipmap"),
        new("EXT_sRGB", "GL_EXT_sRGB"),
        new("EXT_color_buffer_float", "GL_EXT_color_buffer_float"),
        new("EXT_color_buffer_half_float", "GL_EXT_color_buffer_half_float"),
        new("EXT_frag_depth", "GL_EXT_frag_depth"),
        new("EXT_shader_texture_lod", "GL_EXT_shader_texture_lod"),
        new("EXT_blend_minmax", "GL_EXT_blend_minmax"),
        new("EXT_draw_buffers", "GL_EXT_draw_buffers"),
        new("ANGLE_instanced_arrays", "GL_ANGLE_instanced_arrays"),
        new("OES_depth24", "GL_OES_depth24"),
        new("OES_depth32", "GL_OES_depth32"),
        new("WEBGL_depth_texture", "GL_ANGLE_depth_texture"),
        new("WEBGL_draw_buffers", "GL_EXT_draw_buffers"),
        // DXT1/3/5 (+sRGB) name the S3TC functional group; all four
        // tokens ride the recorded backend string, with DXT1 under
        // its EXT name in this ANGLE build (no ANGLE-namespaced DXT1
        // token exists in the binary).
        new("WEBGL_compressed_texture_s3tc", "GL_EXT_texture_compression_dxt1"),
    ];

    /// <summary>ASCII case-insensitive equality for extension names.
    /// Non-ASCII bytes never fold, so exotic casing cannot alias a
    /// different name into the allowlist.</summary>
    public static bool AsciiEquals(string a, string b)
    {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++)
        {
            var x = a[i];
            var y = b[i];
            if (x is >= 'A' and <= 'Z') x = (char)(x + 32);
            if (y is >= 'A' and <= 'Z') y = (char)(y + 32);
            if (x != y) return false;
        }
        return true;
    }

    /// <summary>Registry names whose evidence token is present in the
    /// live backend string set, in table order. The page sees only
    /// this intersection.</summary>
    public static string[] SupportedNames(System.Collections.Generic.IReadOnlyList<string> backendExtensions)
    {
        var backend = new System.Collections.Generic.HashSet<string>(backendExtensions, System.StringComparer.Ordinal);
        var names = new System.Collections.Generic.List<string>();
        foreach (var entry in Allowlist)
        {
            if (backend.Contains(entry.EvidenceToken)) names.Add(entry.RegistryName);
        }
        return [.. names];
    }

    /// <summary>The allowlist row for a requested name, or null when
    /// the name is not listed. Callers still intersect with the live
    /// re-query before enabling.</summary>
    public static AllowEntry? Lookup(string name)
    {
        foreach (var entry in Allowlist)
        {
            if (AsciiEquals(entry.RegistryName, name)) return entry;
        }
        return null;
    }

    private static readonly System.Collections.Generic.HashSet<string> GlBuiltins =
        new(new[]
        {
            "gl_Position", "gl_PointSize", "gl_FragColor", "gl_FragCoord",
            "gl_FrontFacing", "gl_PointCoord",
        }, System.StringComparer.Ordinal);

    private static bool GlBuiltinAllowed(string ident, System.Collections.Generic.ICollection<string> enabled, bool es3 = false)
    {
        if (GlBuiltins.Contains(ident)) return true;
        if (ident == "gl_FragDepthEXT") return enabled.Contains("EXT_frag_depth");
        if (es3 && ident == "gl_FragDepth") return true;
        if (ident == "gl_MaxDrawBuffers") return enabled.Contains("WEBGL_draw_buffers");
        return false;
    }

    private static string StripBlockComments(string source)
    {
        var output = new System.Text.StringBuilder(source.Length);
        var i = 0;
        while (i < source.Length)
        {
            if (i + 1 < source.Length && source[i] == '/' && source[i + 1] == '*')
            {
                var end = source.IndexOf("*/", i + 2, System.StringComparison.Ordinal);
                if (end < 0) break;
                i = end + 2;
                continue;
            }
            output.Append(source[i]);
            i++;
        }
        return output.ToString();
    }

    private static bool IsWordChar(char c)
        => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_';

    // The ruled Q1 pre-pass: the lexical WebGL-difference checks that
    // need no parsing. Anything uncertain passes through to ANGLE,
    // whose verbatim log is the error record. Semantic B5/C4 rules
    // (recursion, loop shape, lvalues, std140 offsets, precision
    // defaults) ride on the compiler of record; the gates-phase
    // conformance run is the check that the split holds.
    public static bool TryCheckShaderSource(string source, System.Collections.Generic.ICollection<string> enabledExtensions, out string error, bool webGL2 = false)
    {
        error = "";
        var flat = StripBlockComments(source);
        var lines = flat.Split('\n');
        var seenToken = false;
        var glScan = new System.Text.StringBuilder();
        foreach (var rawLine in lines)
        {
            var line = rawLine.EndsWith('\r') ? rawLine[..^1] : rawLine;
            var code = line;
            var comment = code.IndexOf("//", System.StringComparison.Ordinal);
            if (comment >= 0) code = code[..comment];
            var trimmed = code.Trim();
            if (trimmed.Length == 0) continue;
            if (trimmed[0] == '#')
            {
                var rest = trimmed[1..].TrimStart();
                var keyword = rest;
                var space = rest.IndexOfAny([' ', '\t']);
                if (space >= 0) keyword = rest[..space];
                if (keyword == "version")
                {
                    // WebGL2 accepts one leading `#version 300 es`;
                    // every other directive still compiles as 1.00.
                    var tail = rest[keyword.Length..].Trim();
                    if (webGL2 && !seenToken && tail == "300 es") continue;
                    error = "WebGL shaders must not contain a #version directive; they compile as GLSL ES 1.00.";
                    return false;
                }
                if (keyword == "extension")
                {
                    var parts = rest.Split([' ', '\t'], System.StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 4 && parts[2] == ":")
                    {
                        if (seenToken)
                        {
                            error = "WebGL #extension directives must precede all non-preprocessor tokens.";
                            return false;
                        }
                        var name = parts[1];
                        if (name.StartsWith("GL_", System.StringComparison.Ordinal)) name = name[3..];
                        var behavior = parts[3];
                        if ((behavior == "enable" || behavior == "require") && !enabledExtensions.Contains(name))
                        {
                            error = "WebGL #extension " + parts[1] + " requires the extension to be enabled with getExtension.";
                            return false;
                        }
                    }
                }
                continue;
            }
            seenToken = true;
            glScan.Append(code);
            glScan.Append('\n');
        }
        var text = glScan.ToString();
        for (var i = 0; i + 2 < text.Length; i++)
        {
            if (text[i] != 'g' || text[i + 1] != 'l' || text[i + 2] != '_') continue;
            if (i > 0 && IsWordChar(text[i - 1])) continue;
            var j = i + 3;
            while (j < text.Length && IsWordChar(text[j])) j++;
            var ident = text[i..j];
            if (!GlBuiltinAllowed(ident, enabledExtensions, webGL2))
            {
                error = "WebGL identifier '" + ident + "' uses the reserved gl_ prefix.";
                return false;
            }
            i = j - 1;
        }
        return true;
    }
}
