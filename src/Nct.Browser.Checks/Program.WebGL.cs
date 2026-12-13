using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Reflection;
using System.Security.Cryptography;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Nct.Browser.Core;
using Nct.Browser.Core.Bidi;
using Nct.Browser.Core.IndexedDb;
using Nct.Browser.Core.JavaScript;
using Nct.Browser.Core.Lexbor;
using Nct.Browser.Core.Resources;
using Nct.Browser.Core.Debug;
using Nct.Browser.Core.Network;
using Nct.Browser.Core.Scheduling;
using Nct.Browser.Rendering;
using Nct.Browser.Rendering.Isolation;
using Nct.Layout.Browser;

internal partial class Program
{
    internal static async Task Section309()
    {
// ---- 309. WebGL conformance (gates phase): acquisition on fresh
// canvases, the Q2 allowlist mechanism, the named judgments, and the
// named gaps. Each check below pins specified behavior; the gaps that
// stay open return NAMED in the run report, not improvised around.
if (LexborHtmlParser.IsAvailable && JavaScriptCoreEngine.IsAvailable)
{
    using var glView = new BrowserPageView(new BrowserSession(new LexborHtmlParser(), new CanvasFetcher()), pageCapabilities: networkGrant);
    await glView.NavigateAsync(new Uri("https://canvas.test/"));
    Check((bool?)glView.Evaluate("typeof document.createElement('canvas').getContext === 'function'") == true,
        "309: created canvases expose getContext");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');c.setAttribute('width','64');c.setAttribute('height','32');document.body.appendChild(c);var gl=c.getContext('webgl');return gl!==null&&typeof gl.getParameter==='function';})()") == true,
        "309: getContext('webgl') acquires on a fresh canvas");
    Check(((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');return gl.getParameter(gl.VERSION);})()") ?? "").Length > 0,
        "309: VERSION answers a non-empty string");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);return c.getContext('webgl').getParameter(0x8869);})()") >= 8,
        "309: MAX_VERTEX_ATTRIBS meets the v1 minimum");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');c.setAttribute('width','64');c.setAttribute('height','32');document.body.appendChild(c);var gl=c.getContext('webgl');return gl.drawingBufferWidth===64&&gl.drawingBufferHeight===32;})()") == true,
        "309: the drawing buffer tracks the canvas attributes");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);return c.getContext('webgl').getContextAttributes().alpha===true;})()") == true,
        "309: context attributes carry the spec defaults");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');return gl!==null&&c.getContext('2d')===null;})()") == true,
        "309: a WebGL canvas refuses a later 2d context");
    Check((bool?)glView.Evaluate("document.getElementById('cv').getContext('webgl2')===null") == true,
        "309: a 2d canvas refuses a later webgl2 context");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');return gl!==null&&typeof gl.getParameter==='function';})()") == true,
        "309: getContext('webgl2') acquires on a fresh canvas");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);return c.getContext('webgl2').getParameter(0x8869);})()") >= 16,
        "309: MAX_VERTEX_ATTRIBS meets the v2 minimum");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var l=gl.getSupportedExtensions();return l instanceof Array&&l.indexOf('WEBGL_lose_context')!==-1;})()") == true,
        "309: WEBGL_lose_context is listed first-wave");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var e=gl.getExtension('WEBGL_lose_context');return e!==null&&gl.getExtension('webgl_lose_context')===e&&typeof e.loseContext==='function'&&typeof e.restoreContext==='function';})()") == true,
        "309: the allowlist matches ASCII case-insensitively with object identity");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var a=gl.getExtension('OES_vertex_array_object');var b=gl.getExtension('ANGLE_instanced_arrays');return a!==null&&gl.getExtension('OES_vertex_array_object')===a&&b!==null;})()") == true,
        "309: bare 1.0 extensions return identical objects");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);return c.getContext('webgl').getExtension('NOPE_nope')===null;})()") == true,
        "309: unknown extension names answer null");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var l=gl.getSupportedExtensions();return gl.getExtension('OES_vertex_array_object')===null&&l.indexOf('OES_vertex_array_object')===-1&&gl.getExtension('WEBGL_lose_context')!==null;})()") == true,
        "309: promoted extensions are core-only in webgl2");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var s=gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE,0);if(s===null)return false;var r=gl.clientWaitSync(s,0,gl.TIMEOUT_IGNORED);var e=gl.getError();gl.deleteSync(s);return gl.isSync(s)===false&&(r===gl.TIMEOUT_EXPIRED||r===gl.CONDITION_SATISFIED)&&e===gl.NO_ERROR;})()") == true,
        "309: clientWaitSync polls without blocking and syncs retire");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var vs=gl.createShader(gl.VERTEX_SHADER);gl.shaderSource(vs,'#version 300 es\\nvoid main(){gl_Position=vec4(0.0);}');gl.compileShader(vs);var fs=gl.createShader(gl.FRAGMENT_SHADER);gl.shaderSource(fs,'#version 300 es\\nprecision highp float;\\nprecision highp int;\\nuniform uint u;\\nout vec4 o;\\nvoid main(){o=vec4(u==3000000000u?1.0:0.0,0.0,0.0,1.0);}');gl.compileShader(fs);var p=gl.createProgram();gl.attachShader(p,vs);gl.attachShader(p,fs);gl.linkProgram(p);if(!gl.getProgramParameter(p,gl.LINK_STATUS))return -1;gl.useProgram(p);var loc=gl.getUniformLocation(p,'u');if(loc===null)return -2;gl.uniform1ui(loc,3000000000);return gl.getUniform(p,loc);})()") == 3000000000,
        "309: getUniform reads uint uniforms past INT_MAX");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var a=[];for(var i=0;i<16;i++)a.push(gl.NONE);gl.drawBuffers(a);return gl.getError();})()") == 0x501,
        "309: a drawBuffers list past the attachment maximum is INVALID_VALUE");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.drawBuffers([gl.COLOR_ATTACHMENT0+8]);return gl.getError();})()") == 0x500,
        "309: a drawBuffers attachment past the maximum is INVALID_ENUM");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.drawBuffers([gl.NONE]);return gl.getError()===gl.NO_ERROR;})()") == true,
        "309: a single NONE draw buffer is accepted");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.bindBufferBase(gl.TRANSFORM_FEEDBACK_BUFFER,4,null);return gl.getError();})()") == 0x501,
        "309: transform-feedback binding index 4 is INVALID_VALUE");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.beginTransformFeedback(gl.TRIANGLES);return gl.getError();})()") == 0x502,
        "309: beginTransformFeedback needs a live program");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var s=gl.getInternalformatParameter(gl.RENDERBUFFER,gl.RGBA8,0x8CAB);return Array.isArray(s)&&s.length>=1;})()") == true,
        "309: SAMPLES answers an array of sample counts");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var n=gl.getInternalformatParameter(gl.RENDERBUFFER,gl.RGBA8,0x9380);return typeof n==='number'&&n>=0;})()") == true,
        "309: NUM_SAMPLE_COUNTS answers a count");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var b=gl.getInternalformatParameter(gl.FRAMEBUFFER,gl.RGBA8,0x8CAB);var e=gl.getError();return b===null&&e===gl.INVALID_ENUM?e:-1;})()") == 0x500,
        "309: a non-queryable internalformat target is INVALID_ENUM");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.texStorage2D(gl.TEXTURE_2D,1,0x84F9,64,64);return gl.getError();})()") == 0x500,
        "309: unsized DEPTH_STENCIL is not tex-storable");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var r=gl.createRenderbuffer();gl.bindRenderbuffer(gl.RENDERBUFFER,r);gl.renderbufferStorage(gl.RENDERBUFFER,0x84F9,64,64);return gl.getError();})()") == 0x500,
        "309: DEPTH_STENCIL v1 renderbuffer storage is INVALID_ENUM on this driver");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');c.setAttribute('width','4');c.setAttribute('height','2');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.clearColor(1,0,0,1);gl.clear(gl.COLOR_BUFFER_BIT);var e0=gl.getError();var px=new Uint8Array(32);gl.readPixels(0,0,4,2,gl.RGBA,gl.UNSIGNED_BYTE,px);var e1=gl.getError();return e0===0&&e1===0&&px[0]===255&&px[12]===255;})()") == true,
        "309: tight readPixels round-trips the cleared color");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');c.setAttribute('width','3');c.setAttribute('height','2');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.clearColor(1,0,0,1);gl.clear(gl.COLOR_BUFFER_BIT);gl.pixelStorei(gl.PACK_ALIGNMENT,8);var px=new Uint8Array(28);gl.readPixels(0,0,3,2,gl.RGBA,gl.UNSIGNED_BYTE,px);var e=gl.getError();return e===0&&px[0]===255&&px[12]===0&&px[16]===255;})()") == true,
        "309: PACK_ALIGNMENT 8 strides padded rows");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.compressedTexImage2D(gl.TEXTURE_2D,0,0x8D64,4,4,0,16,new Uint8Array(8));return gl.getError()===gl.INVALID_ENUM;})()") == true,
        "309: ETC2 without an allowlisted extension is INVALID_ENUM");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');return typeof gl.mapBufferRange==='undefined';})()") == true,
        "309: MapBufferRange stays absent");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');c.setAttribute('width','16');c.setAttribute('height','16');document.body.appendChild(c);var gl=c.getContext('webgl');var p=gl.createProgram();var ext=gl.getExtension('WEBGL_lose_context');var pre=gl.getParameter(gl.VERSION)!==null;var fired=false;c.addEventListener('webglcontextlost',function(){fired=true;});ext.loseContext();window.__lc=gl;window.__lp=p;window.__lext=ext;return pre&&fired;})()") == true,
        "309: loseContext fires webglcontextlost on a live context");
    Check((bool?)glView.Evaluate("window.__lc.isContextLost()===true") == true,
        "309: isContextLost answers true while lost");
    Check((bool?)glView.Evaluate("window.__lc.getError()===0x9242&&window.__lc.getError()===0") == true,
        "309: CONTEXT_LOST_WEBGL answers once, then NO_ERROR");
    Check((bool?)glView.Evaluate("window.__lc.getParameter(window.__lc.VERSION)===null&&window.__lc.getExtension('WEBGL_lose_context')===null&&window.__lc.getSupportedExtensions()===null&&window.__lc.getContextAttributes()===null") == true,
        "309: nullable getters answer null while lost");
    Check((bool?)glView.Evaluate("window.__lc.getAttribLocation(window.__lp,'x')===-1&&window.__lc.isEnabled(window.__lc.DEPTH_TEST)===false&&window.__lc.isBuffer(window.__lc.createBuffer())===false") == true,
        "309: locations, enables and object tests go zero while lost");
    Check((bool?)glView.Evaluate("window.__lc.createBuffer()===null&&window.__lc.checkFramebufferStatus(window.__lc.FRAMEBUFFER)===0x8CDD") == true,
        "309: creation fails null and the framebuffer reads unsupported while lost");
    Check((bool?)glView.Evaluate("window.__lext.restoreContext()||true") == true,
        "309: restoreContext runs the restore path");
    Check((bool?)glView.Evaluate("window.__lc.isContextLost()===false&&window.__lc.getParameter(window.__lc.VERSION)!==null&&window.__lc.createBuffer()!==null") == true,
        "309: the context restores live with working creation");
    // W6: the ToUint32 window. Unsigned-long IDL params wrap silently
    // (negatives, fractions, NaN to 0, past 2^32); the checks below pin
    // each crossing, including the spec error where one applies.
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var vs=gl.createShader(gl.VERTEX_SHADER);gl.shaderSource(vs,'#version 300 es\\nvoid main(){gl_Position=vec4(0.0);}');gl.compileShader(vs);var fs=gl.createShader(gl.FRAGMENT_SHADER);gl.shaderSource(fs,'#version 300 es\\nprecision highp float;\\nprecision highp int;\\nuniform uint u;\\nout vec4 o;\\nvoid main(){o=vec4(u==3000000000u?1.0:0.0,0.0,0.0,1.0);}');gl.compileShader(fs);var p=gl.createProgram();gl.attachShader(p,vs);gl.attachShader(p,fs);gl.linkProgram(p);if(!gl.getProgramParameter(p,gl.LINK_STATUS))return false;gl.useProgram(p);var loc=gl.getUniformLocation(p,'u');if(loc===null)return false;window.__ugl=gl;window.__up=p;window.__uloc=loc;return true;})()") == true,
        "309: W6 uint program links for the conversion battery");
    Check((double?)glView.Evaluate("window.__ugl.uniform1ui(window.__uloc,-1);window.__ugl.getUniform(window.__up,window.__uloc)") == 4294967295,
        "309: W6 uniform1ui(-1) wraps to 2^32-1");
    Check((double?)glView.Evaluate("window.__ugl.uniform1ui(window.__uloc,4294967296);window.__ugl.getUniform(window.__up,window.__uloc)") == 0,
        "309: W6 uniform1ui(2^32) wraps to 0");
    Check((double?)glView.Evaluate("window.__ugl.uniform1ui(window.__uloc,1.9);window.__ugl.getUniform(window.__up,window.__uloc)") == 1,
        "309: W6 uniform1ui truncates fractions");
    Check((double?)glView.Evaluate("window.__ugl.uniform1ui(window.__uloc,NaN);window.__ugl.getUniform(window.__up,window.__uloc)") == 0,
        "309: W6 uniform1ui maps NaN to 0");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var vs=gl.createShader(gl.VERTEX_SHADER);gl.shaderSource(vs,'#version 300 es\\nvoid main(){gl_Position=vec4(0.0);}');gl.compileShader(vs);var fs=gl.createShader(gl.FRAGMENT_SHADER);gl.shaderSource(fs,'#version 300 es\\nprecision highp float;\\nprecision highp int;\\nuniform uint arr[2];\\nout vec4 o;\\nvoid main(){o=vec4(arr[0]==4294967295u&&arr[1]==0u?1.0:0.0,0.0,0.0,1.0);}');gl.compileShader(fs);var p=gl.createProgram();gl.attachShader(p,vs);gl.attachShader(p,fs);gl.linkProgram(p);if(!gl.getProgramParameter(p,gl.LINK_STATUS))return false;gl.useProgram(p);var loc=gl.getUniformLocation(p,'arr');if(loc===null)return false;gl.uniform1uiv(loc,[-1,4294967296]);var a=gl.getUniform(p,loc);return a[0]===4294967295&&a[1]===0;})()") == true,
        "309: W6 uniform1uiv wraps each element");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var vs=gl.createShader(gl.VERTEX_SHADER);gl.shaderSource(vs,'#version 300 es\\nvoid main(){gl_Position=vec4(0.0);}');gl.compileShader(vs);var fs=gl.createShader(gl.FRAGMENT_SHADER);gl.shaderSource(fs,'#version 300 es\\nprecision highp float;\\nprecision highp int;\\nuniform int k;\\nout vec4 o;\\nvoid main(){o=vec4(float(k),0.0,0.0,1.0);}');gl.compileShader(fs);var p=gl.createProgram();gl.attachShader(p,vs);gl.attachShader(p,fs);gl.linkProgram(p);if(!gl.getProgramParameter(p,gl.LINK_STATUS))return false;gl.useProgram(p);var loc=gl.getUniformLocation(p,'k');if(loc===null)return false;gl.uniform1iv(loc,[1.9]);return gl.getUniform(p,loc)===1;})()") == true,
        "309: W6 uniform1iv sequences convert per element");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var vs=gl.createShader(gl.VERTEX_SHADER);gl.shaderSource(vs,'#version 300 es\\nvoid main(){gl_Position=vec4(0.0);}');gl.compileShader(vs);var fs=gl.createShader(gl.FRAGMENT_SHADER);gl.shaderSource(fs,'#version 300 es\\nprecision highp float;\\nout vec4 o;\\nvoid main(){o=vec4(1.0);}');gl.compileShader(fs);var p=gl.createProgram();gl.attachShader(p,vs);gl.attachShader(p,fs);gl.linkProgram(p);gl.useProgram(p);var b=gl.createBuffer();gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,b);gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,new Uint8Array(16),gl.STATIC_DRAW);gl.drawRangeElements(gl.TRIANGLES,2147483647,2147483648,2147483647,gl.UNSIGNED_BYTE,0);return gl.getError();})()") == 0x502,
        "309: W6 drawRangeElements accepts the 2^31 boundary, then bounds fail");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.drawRangeElements(gl.TRIANGLES,5,3,4,gl.UNSIGNED_BYTE,0);return gl.getError();})()") == 0x501,
        "309: W6 drawRangeElements still rejects end below start");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var b=gl.createBuffer();gl.bindBuffer(gl.UNIFORM_BUFFER,b);gl.bufferData(gl.UNIFORM_BUFFER,64,gl.DYNAMIC_DRAW);return gl.getError();})()") == 0,
        "309: W6 UBO setup is clean before the range call");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var b=gl.createBuffer();gl.bindBuffer(gl.UNIFORM_BUFFER,b);gl.bufferData(gl.UNIFORM_BUFFER,64,gl.DYNAMIC_DRAW);gl.bindBufferRange(gl.UNIFORM_BUFFER,0,b,0.5,16);return gl.getError();})()") == 0,
        "309: W6 bindBufferRange truncates a fractional offset");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var b=gl.createBuffer();gl.bindBuffer(gl.UNIFORM_BUFFER,b);gl.bufferData(gl.UNIFORM_BUFFER,64,gl.DYNAMIC_DRAW);gl.bindBufferRange(gl.UNIFORM_BUFFER,0,b,0,NaN);return gl.getError();})()") == 0x501,
        "309: W6 bindBufferRange rejects a NaN size");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var b=gl.createBuffer();gl.bindBuffer(gl.UNIFORM_BUFFER,b);gl.bufferData(gl.UNIFORM_BUFFER,64,gl.DYNAMIC_DRAW);gl.bindBufferRange(gl.UNIFORM_BUFFER,0,b,0,-1);return gl.getError();})()") == 0x501,
        "309: W6 bindBufferRange rejects a negative size");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var b=gl.createBuffer();gl.bindBuffer(gl.UNIFORM_BUFFER,b);gl.bufferData(gl.UNIFORM_BUFFER,64,gl.DYNAMIC_DRAW);gl.bindBufferRange(gl.UNIFORM_BUFFER,0,b,0,0);return gl.getError();})()") == 0x501,
        "309: W6 bindBufferRange rejects a zero size");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var p=gl.createProgram();gl.bindAttribLocation(p,2147483648,'a');var e0=gl.getError();gl.bindAttribLocation(p,-1,'a');var e1=gl.getError();return e0===0x501&&e1===0x501;})()") == true,
        "309: W6 bindAttribLocation rejects past the attribute maximum");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var vs=gl.createShader(gl.VERTEX_SHADER);gl.shaderSource(vs,'#version 300 es\\nuniform Block{vec4 x;};\\nvoid main(){gl_Position=x;}');gl.compileShader(vs);var fs=gl.createShader(gl.FRAGMENT_SHADER);gl.shaderSource(fs,'#version 300 es\\nprecision highp float;\\nout vec4 o;\\nvoid main(){o=vec4(1.0);}');gl.compileShader(fs);var p=gl.createProgram();gl.attachShader(p,vs);gl.attachShader(p,fs);gl.linkProgram(p);gl.uniformBlockBinding(p,2147483648,0);var e0=gl.getError();gl.uniformBlockBinding(p,0,4294967295);var e1=gl.getError();gl.uniformBlockBinding(p,0,-1);var e2=gl.getError();return e0===0x501&&e1===0x501&&e2===0x501;})()") == true,
        "309: W6 uniformBlockBinding rejects past block and binding limits");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');gl.stencilMask(4294967295);var e=gl.getError();return e===0&&gl.getParameter(gl.STENCIL_WRITEMASK)===4294967295;})()") == true,
        "309: W6 stencilMask(2^32-1) round-trips the full mask");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');return gl.STENCIL_WRITEMASK===0x0B98;})()") == true,
        "309: W6 STENCIL_WRITEMASK carries the IDL value");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');gl.stencilFunc(gl.ALWAYS,0,4294967295);return gl.getError()===0;})()") == true,
        "309: W6 stencil func ref takes the full uint");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.vertexAttribDivisor(0,4294967295);return gl.getError()===0;})()") == true,
        "309: W6 divisor takes the full uint range");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');gl.enableVertexAttribArray(2147483648);var e0=gl.getError();gl.enableVertexAttribArray(-1);var e1=gl.getError();return e0===0x501&&e1===0x501;})()") == true,
        "309: W6 attribute indices reject past the maximum");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var a=gl.getIndexedParameter(gl.TRANSFORM_FEEDBACK_BUFFER_START,4);var e0=gl.getError();var b=gl.getIndexedParameter(gl.TRANSFORM_FEEDBACK_BUFFER_START,2147483648);var e1=gl.getError();return a===null&&b===null&&e0===0x501&&e1===0x501;})()") == true,
        "309: W6 indexed queries reject past the binding points");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var b=gl.createBuffer();gl.bindBuffer(gl.UNIFORM_BUFFER,b);gl.bufferData(gl.UNIFORM_BUFFER,16,gl.STATIC_DRAW);gl.bindBufferBase(gl.UNIFORM_BUFFER,0,b);var q=gl.getIndexedParameter(gl.UNIFORM_BUFFER_BINDING,0);return q===b;})()") == true,
        "309: W6 indexed binding queries resolve the bound object");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var b=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,b);gl.bufferData(gl.ARRAY_BUFFER,-1,gl.STATIC_DRAW);var e0=gl.getError();gl.bufferData(gl.ARRAY_BUFFER,NaN,gl.STATIC_DRAW);var e1=gl.getError();gl.bufferData(gl.ARRAY_BUFFER,1.5,gl.STATIC_DRAW);var e2=gl.getError();return e0===0x501&&e1===0x501&&e2===0;})()") == true,
        "309: W6 bufferData sizes reject negative and NaN, truncate fractions");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var a=gl.createBuffer();var b=gl.createBuffer();gl.bindBuffer(gl.COPY_READ_BUFFER,a);gl.bufferData(gl.COPY_READ_BUFFER,16,gl.STATIC_DRAW);gl.bindBuffer(gl.COPY_WRITE_BUFFER,b);gl.bufferData(gl.COPY_WRITE_BUFFER,16,gl.STATIC_DRAW);gl.copyBufferSubData(gl.COPY_READ_BUFFER,gl.COPY_WRITE_BUFFER,2147483648,0,1);var e0=gl.getError();gl.copyBufferSubData(gl.COPY_READ_BUFFER,gl.COPY_WRITE_BUFFER,-1,0,1);var e1=gl.getError();return e0===0x501&&e1===0x501;})()") == true,
        "309: W6 copy offsets reject past the buffer end");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var b=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,b);gl.bufferData(gl.ARRAY_BUFFER,16,gl.STATIC_DRAW);var dst=new Uint8Array(16);gl.getBufferSubData(gl.ARRAY_BUFFER,2147483648,dst);var e0=gl.getError();gl.getBufferSubData(gl.ARRAY_BUFFER,0,dst,0,4294967295);var e1=gl.getError();return e0===0x501&&e1===0x501;})()") == true,
        "309: W6 getBufferSubData rejects past the buffer end");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var b=gl.createBuffer();gl.bindBuffer(gl.ARRAY_BUFFER,b);gl.bufferData(gl.ARRAY_BUFFER,16,gl.STATIC_DRAW);gl.vertexAttribIPointer(0,1,gl.BYTE,0,NaN);var e0=gl.getError();gl.vertexAttribIPointer(0,1,gl.BYTE,0,0.5);var e1=gl.getError();return e0===0&&e1===0;})()") == true,
        "309: W6 attribute offsets map NaN to 0 and truncate");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var p=gl.createBuffer();gl.bindBuffer(gl.PIXEL_PACK_BUFFER,p);gl.bufferData(gl.PIXEL_PACK_BUFFER,64,gl.STATIC_DRAW);gl.readPixels(0,0,2,2,gl.RGBA,gl.UNSIGNED_BYTE,NaN);return gl.getError()===0x501;})()") == true,
        "309: W6 pack-buffer NaN offsets are INVALID_VALUE");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');gl.drawArrays(gl.TRIANGLES,0,3);var e0=gl.getError();gl.drawArrays(0x9999,0,3);var e1=gl.getError();return e0===0x502&&e1===0x500;})()") == true,
        "309: W7 draws fail liveness after shape, with the spec codes");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var vs=gl.createShader(gl.VERTEX_SHADER);gl.shaderSource(vs,'void main(){gl_Position=vec4(0.0);}');gl.compileShader(vs);var fs=gl.createShader(gl.FRAGMENT_SHADER);gl.shaderSource(fs,'precision mediump float;\\nvoid main(){gl_FragColor=vec4(1.0);}');gl.compileShader(fs);var p=gl.createProgram();gl.attachShader(p,vs);gl.attachShader(p,fs);gl.linkProgram(p);return gl.getError()===0&&gl.getShaderParameter(vs,gl.COMPILE_STATUS)===true&&gl.getShaderParameter(fs,gl.COMPILE_STATUS)===true&&gl.getProgramParameter(p,gl.LINK_STATUS)===true;})()") == true,
        "309: W7 v1 shaders compile and link clean");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var vs=gl.createShader(gl.VERTEX_SHADER);gl.shaderSource(vs,'void main(){gl_Position=vec4(0.0);}');gl.compileShader(vs);var fs=gl.createShader(gl.FRAGMENT_SHADER);gl.shaderSource(fs,'precision mediump float;\\nvoid main(){gl_FragColor=vec4(1.0);}');gl.compileShader(fs);var p=gl.createProgram();gl.attachShader(p,vs);gl.attachShader(p,fs);gl.linkProgram(p);return typeof gl.getProgramParameter(p,gl.LINK_STATUS)+'/'+typeof gl.getShaderParameter(vs,gl.COMPILE_STATUS)+'/'+typeof gl.getProgramParameter(p,gl.ACTIVE_UNIFORMS);})()") == "boolean/boolean/number",
        "309: W7 status getters answer booleans and counts answer numbers");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var vs=gl.createShader(gl.VERTEX_SHADER);gl.shaderSource(vs,'void main(){gl_Position=vec4(0.0);}');gl.compileShader(vs);var fs=gl.createShader(gl.FRAGMENT_SHADER);gl.shaderSource(fs,'precision mediump float;\\nvoid main(){gl_FragColor=vec4(1.0);}');gl.compileShader(fs);var p=gl.createProgram();gl.attachShader(p,vs);gl.attachShader(p,fs);gl.linkProgram(p);if(!gl.getProgramParameter(p,gl.LINK_STATUS))return -1;gl.useProgram(p);var f=gl.createFramebuffer();gl.bindFramebuffer(gl.FRAMEBUFFER,f);gl.drawArrays(gl.TRIANGLES,0,3);return gl.getError();})()") == 0x0506,
        "309: W7 draws on an incomplete framebuffer read back");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var q=gl.createQuery();gl.beginQuery(gl.ANY_SAMPLES_PASSED,q);gl.endQuery(gl.ANY_SAMPLES_PASSED);var t=typeof gl.getQueryParameter(q,gl.QUERY_RESULT_AVAILABLE);var a=gl.getVertexAttrib(0,gl.VERTEX_ATTRIB_ARRAY_ENABLED);return t+'/'+typeof a;})()") == "boolean/boolean",
        "309: W7 query availability and attrib enable answer booleans");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var vs=gl.createShader(gl.VERTEX_SHADER);gl.shaderSource(vs,'#version 300 es\\nvoid main(){gl_Position=vec4(0);}');gl.compileShader(vs);var fs=gl.createShader(gl.FRAGMENT_SHADER);gl.shaderSource(fs,'#version 300 es\\nprecision mediump float;out vec4 o;\\nvoid main(){o=vec4(1);}');gl.compileShader(fs);var p=gl.createProgram();gl.attachShader(p,vs);gl.attachShader(p,fs);gl.linkProgram(p);return gl.getProgramParameter(p,0x8A36);})()") is not null,
        "309: W7 v2 program block count reads back");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var vs=gl.createShader(gl.VERTEX_SHADER);gl.shaderSource(vs,'void main(){gl_Position=vec4(0.0);}');gl.compileShader(vs);var fs=gl.createShader(gl.FRAGMENT_SHADER);gl.shaderSource(fs,'precision mediump float;\\nvoid main(){gl_FragColor=vec4(1.0);}');gl.compileShader(fs);var p=gl.createProgram();gl.attachShader(p,vs);gl.attachShader(p,fs);gl.linkProgram(p);gl.useProgram(p);var f=gl.createFramebuffer();gl.bindFramebuffer(gl.FRAMEBUFFER,f);gl.drawArrays(gl.TRIANGLES,0,3);gl.getError();return gl.getError();})()") == 0,
        "309: W7 the framebuffer error clears with no driver residue");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var b=gl.createBuffer();gl.bindBuffer(gl.ELEMENT_ARRAY_BUFFER,b);gl.bufferData(gl.ELEMENT_ARRAY_BUFFER,new Uint32Array([0,0,0]),gl.STATIC_DRAW);gl.drawElements(gl.TRIANGLES,3,gl.UNSIGNED_INT,0);var e0=gl.getError();gl.getExtension('OES_element_index_uint');gl.drawElements(gl.TRIANGLES,3,gl.UNSIGNED_INT,0);var e1=gl.getError();return e0===0x500&&e1===0x502;})()") == true,
        "309: W7 uint indices need their extension, then fail liveness");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');return typeof gl.texImage3D+'/'+typeof gl.texSubImage3D+'/'+typeof gl.copyTexSubImage3D;})()") == "function/function/function",
        "309: W1 3D uploads exist on v2 contexts");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');return typeof gl.texImage3D;})()") == "undefined",
        "309: W1 3D uploads stay absent on v1 contexts");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,2,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array(32));return gl.getError();})()") == 0,
        "309: W1 3D RGBA upload lands");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);gl.pixelStorei(gl.UNPACK_ROW_LENGTH,4);gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array(24));return gl.getError();})()") == 0,
        "309: W1 3D upload honors row length");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);gl.pixelStorei(gl.UNPACK_ROW_LENGTH,4);gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array(23));return gl.getError();})()") == 0x502,
        "309: W1 short strided 3D data fails");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);gl.pixelStorei(gl.UNPACK_SKIP_PIXELS,1);gl.pixelStorei(gl.UNPACK_SKIP_ROWS,1);gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,1,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array(28));return gl.getError();})()") == 0,
        "309: W1 3D upload honors pixel skips");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);var z=new Uint8Array(32);gl.texImage3D(gl.TEXTURE_3D,-1,gl.RGBA8,2,2,2,0,gl.RGBA,gl.UNSIGNED_BYTE,z);var e0=gl.getError();gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,-2,2,2,0,gl.RGBA,gl.UNSIGNED_BYTE,z);var e1=gl.getError();gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,2,1,gl.RGBA,gl.UNSIGNED_BYTE,z);var e2=gl.getError();return e0===0x501&&e1===0x501&&e2===0x501;})()") == true,
        "309: W1 3D level, size and border validate");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);var z=new Uint8Array(32);gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA,2,2,2,0,gl.RGBA,gl.UNSIGNED_BYTE,z);var e0=gl.getError();gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,2,0,gl.RGB,gl.UNSIGNED_BYTE,z);var e1=gl.getError();gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,2,0,gl.RGBA,gl.FLOAT,new Uint8Array(128));var e2=gl.getError();return e0===0x500&&e1===0x502&&e2===0x500;})()") == true,
        "309: W1 3D internalformat, format and type validate");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);var b=gl.createBuffer();gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER,b);gl.bufferData(gl.PIXEL_UNPACK_BUFFER,32,gl.STATIC_DRAW);gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,2,0,gl.RGBA,gl.UNSIGNED_BYTE,0);var e0=gl.getError();gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,2,0,gl.RGBA,gl.UNSIGNED_BYTE,29);var e1=gl.getError();gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,2,0,gl.RGBA,gl.UNSIGNED_BYTE,-1);var e2=gl.getError();return e0===0&&e1!==0&&e2===0x501;})()") == true,
        "309: W1 3D unpack-buffer offsets validate and surface");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);var d=new Uint8Array(36);gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,2,0,gl.RGBA,gl.UNSIGNED_BYTE,d,4);var e0=gl.getError();gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,2,0,gl.RGBA,gl.UNSIGNED_BYTE,d,5);var e1=gl.getError();return e0===0&&e1===0x502;})()") == true,
        "309: W1 3D source offsets slice and bound");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,2,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array(32));gl.texSubImage3D(gl.TEXTURE_3D,0,1,1,1,1,1,1,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array([9,9,9,9]));var e0=gl.getError();gl.texSubImage3D(gl.TEXTURE_3D,0,2,0,0,1,1,1,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array(4));var e1=gl.getError();gl.texSubImage3D(gl.TEXTURE_3D,0,0,0,0,1,1,1,gl.RGB,gl.UNSIGNED_BYTE,new Uint8Array(3));var e2=gl.getError();return e0===0&&e1===0x501&&e2===0x502;})()") == true,
        "309: W1 3D subimage lands and bounds");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.texSubImage3D(gl.TEXTURE_3D,0,0,0,0,1,1,1,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array(4));return gl.getError();})()") == 0x502,
        "309: W1 3D subimage needs its texture");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,4,4,1,0,gl.RGBA,gl.UNSIGNED_BYTE,null);gl.copyTexSubImage3D(gl.TEXTURE_3D,0,0,0,0,0,0,2,2);var e0=gl.getError();gl.copyTexSubImage3D(gl.TEXTURE_3D,0,0,0,0,0,0,-2,2);var e1=gl.getError();return e0===0&&e1===0x501;})()") == true,
        "309: W1 3D copy lands and validates");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.pixelStorei(gl.UNPACK_ROW_LENGTH,5);var e0=gl.getError();var v=gl.getParameter(gl.UNPACK_ROW_LENGTH);gl.pixelStorei(gl.UNPACK_ROW_LENGTH,-1);var e1=gl.getError();return e0===0&&v===5&&e1===0x501;})()") == true,
        "309: W1 unpack stride stores and reflects");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');gl.pixelStorei(gl.UNPACK_ROW_LENGTH,4);return gl.getError();})()") == 0x500,
        "309: W1 unpack stride stays v2-only");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.clearColor(1,0,0,1);gl.clear(gl.COLOR_BUFFER_BIT);gl.pixelStorei(gl.PACK_ROW_LENGTH,5);var d=new Uint8Array(28);gl.readPixels(0,0,2,2,gl.RGBA,gl.UNSIGNED_BYTE,d);return d[0]===255&&d[8]===0&&d[20]===255&&gl.getError()===0;})()") == true,
        "309: W1 pack stride lands in the destination");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');return typeof gl.compressedTexImage3D+'/'+typeof gl.compressedTexSubImage3D;})()") == "function/function",
        "309: W3 3D compressed uploads exist on v2 contexts");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');return typeof gl.compressedTexImage3D;})()") == "undefined",
        "309: W3 3D compressed uploads stay absent on v1 contexts");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');return gl.COMPRESSED_RGB8_ETC2===0x9274&&gl.COMPRESSED_RGBA8_ETC2_EAC===0x9278&&gl.COMPRESSED_R11_EAC===0x9270;})()") == true,
        "309: W3 ETC2/EAC enums ride the v2 table");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);gl.compressedTexImage3D(gl.TEXTURE_3D,0,gl.COMPRESSED_RGB8_ETC2,4,4,1,0,8,new Uint8Array(8));return gl.getError();})()") == 0x500,
        "309: W3 ETC2 without the extension is INVALID_ENUM");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);var b=gl.createBuffer();gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER,b);gl.bufferData(gl.PIXEL_UNPACK_BUFFER,8,gl.STATIC_DRAW);gl.compressedTexImage3D(gl.TEXTURE_3D,0,gl.COMPRESSED_RGB8_ETC2,4,4,1,0,8,0);return gl.getError();})()") == 0x500,
        "309: W3 ETC2 unpack offsets need the extension too");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);gl.compressedTexImage3D(gl.TEXTURE_3D,-1,gl.COMPRESSED_RGB8_ETC2,4,4,1,0,8,new Uint8Array(8));var e0=gl.getError();gl.compressedTexImage3D(0x0DE1,0,gl.COMPRESSED_RGB8_ETC2,4,4,1,0,8,new Uint8Array(8));var e1=gl.getError();gl.compressedTexImage3D(gl.TEXTURE_3D,0,0x1234,4,4,1,0,8,new Uint8Array(8));var e2=gl.getError();return e0===0x501&&e1===0x500&&e2===0x500;})()") == true,
        "309: W3 3D compressed level, target and format validate");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.compressedTexSubImage3D(gl.TEXTURE_3D,0,0,0,0,2,2,2,32,new Uint8Array(32));var e0=gl.getError();var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);gl.texImage3D(gl.TEXTURE_3D,0,gl.RGBA8,2,2,2,0,gl.RGBA,gl.UNSIGNED_BYTE,new Uint8Array(32));gl.compressedTexSubImage3D(gl.TEXTURE_3D,0,0,0,0,2,2,2,32,new Uint8Array(32));var e1=gl.getError();gl.compressedTexSubImage3D(gl.TEXTURE_3D,0,5,0,0,2,2,2,32,new Uint8Array(32));var e2=gl.getError();return e0===0x502&&e1===0x502&&e2===0x501;})()") == true,
        "309: W3 3D compressed subimage needs texture, bounds and format");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');return gl.getExtension('WEBGL_compressed_texture_etc')===null&&gl.getSupportedExtensions().indexOf('WEBGL_compressed_texture_etc')===-1;})()") == true,
        "309: W3 ETC2 stays out of the allowlist");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var e=gl.getExtension('WEBGL_compressed_texture_s3tc');return (e!==null)+'/'+(e.COMPRESSED_RGBA_S3TC_DXT5_EXT===0x83F3)+'/'+(gl.getSupportedExtensions().indexOf('WEBGL_compressed_texture_s3tc')!==-1);})()") == "true/true/true",
        "309: W2 S3TC lands with its backend evidence");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);var e=gl.getExtension('WEBGL_compressed_texture_s3tc');gl.compressedTexImage2D(gl.TEXTURE_2D,0,e.COMPRESSED_RGB_S3TC_DXT1_EXT,4,4,0,8,new Uint8Array(8));return gl.getError();})()") == 0,
        "309: W2 2D DXT1 upload lands");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.compressedTexImage2D(gl.TEXTURE_2D,0,0x83F3,4,4,0,16,new Uint8Array(16));var e0=gl.getError();gl.getExtension('WEBGL_compressed_texture_s3tc');gl.compressedTexImage2D(gl.TEXTURE_2D,0,0x83F3,4,4,0,16,new Uint8Array(16));var e1=gl.getError();return e0===0x500&&e1===0;})()") == true,
        "309: W2 enabling S3TC flips the gate");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.getExtension('WEBGL_compressed_texture_s3tc');gl.compressedTexImage2D(gl.TEXTURE_2D,0,0x83F0,8,8,0,32,new Uint8Array(32));var e0=gl.getError();gl.compressedTexImage2D(gl.TEXTURE_2D,0,0x83F0,8,8,0,16,new Uint8Array(32));var e1=gl.getError();gl.compressedTexImage2D(gl.TEXTURE_2D,0,0x83F0,4,4,0,8,new Uint8Array(7));var e2=gl.getError();return e0===0&&e1===0x501&&e2===0x502;})()") == true,
        "309: W2 2D block size, image size and data bound");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.getExtension('WEBGL_compressed_texture_s3tc');gl.compressedTexImage2D(gl.TEXTURE_2D,0,0x83F0,8,8,0,32,new Uint8Array(32));gl.compressedTexImage2D(gl.TEXTURE_2D,0,0x83F0,5,5,0,32,new Uint8Array(32));var e3=gl.getError();gl.compressedTexSubImage2D(gl.TEXTURE_2D,0,4,0,2,2,8,new Uint8Array(8));var e4=gl.getError();return e3===0x502&&e4===0x502;})()") == true,
        "309: W2 refused uploads keep their dimensions");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.getExtension('WEBGL_compressed_texture_s3tc');var b=gl.createBuffer();gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER,b);gl.bufferData(gl.PIXEL_UNPACK_BUFFER,8,gl.STATIC_DRAW);gl.compressedTexImage2D(gl.TEXTURE_2D,0,0x83F0,4,4,0,8,0);var e0=gl.getError();gl.compressedTexImage2D(gl.TEXTURE_2D,0,0x83F0,4,4,0,8,new Uint8Array(8));var e1=gl.getError();var c2=document.createElement('canvas');document.body.appendChild(c2);var h=c2.getContext('webgl2');var u=h.createTexture();h.bindTexture(h.TEXTURE_2D,u);h.getExtension('WEBGL_compressed_texture_s3tc');var d=new Uint8Array(12);h.compressedTexImage2D(h.TEXTURE_2D,0,0x83F0,4,4,0,8,d,4);var e2=h.getError();return e0===0&&e1===0x502&&e2===0;})()") == true,
        "309: W2 2D unpack offsets and source offsets land");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.getExtension('WEBGL_compressed_texture_s3tc');gl.compressedTexImage2D(gl.TEXTURE_2D,0,0x83F3,4,4,0,16,new Uint8Array(16));gl.compressedTexSubImage2D(gl.TEXTURE_2D,0,0,0,4,4,16,new Uint8Array([1,2,3,4,5,6,7,8,1,2,3,4,5,6,7,8]));var e0=gl.getError();gl.compressedTexSubImage2D(gl.TEXTURE_2D,0,1,0,4,4,16,new Uint8Array(16));var e1=gl.getError();return e0===0x502&&e1===0x501;})()") == true,
        "309: W2 2D compressed subimage stops at the driver, bounds first");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);gl.getExtension('WEBGL_compressed_texture_s3tc');gl.compressedTexImage3D(gl.TEXTURE_3D,0,0x83F3,4,4,1,0,16,new Uint8Array(16));return gl.getError();})()") == 0x502,
        "309: W2 3D DXT5 stops at the driver");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);gl.getExtension('WEBGL_compressed_texture_s3tc');gl.compressedTexImage3D(gl.TEXTURE_3D,0,0x83F0,4,4,1,0,8,new Uint8Array(7));return gl.getError();})()") == 0x502,
        "309: W2 short 3D block data fails");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var e0=(gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE,1),gl.getError());return e0===0x501;})()") == true,
        "309: W6 fenceSync flags must be zero");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var s=gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE,0);gl.waitSync(s,0,1);var e0=gl.getError();gl.waitSync(s,0,gl.TIMEOUT_IGNORED);var e1=gl.getError();gl.deleteSync(s);return e0===0x501&&e1===0;})()") == true,
        "309: W6 waitSync takes only TIMEOUT_IGNORED");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.drawBuffers([NaN]);return gl.getError()===0;})()") == true,
        "309: W6 drawBuffers maps a NaN element to NONE");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');gl.lineWidth(NaN);var e0=gl.getError();gl.sampleCoverage(2,false);var e1=gl.getError();return e0===0x501&&e1===0;})()") == true,
        "309: W6 lineWidth rejects NaN, coverage clamps");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');gl.blendEquation(0x8007);var e0=gl.getError();var x=gl.getExtension('EXT_blend_minmax');gl.blendEquation(0x8007);var e1=gl.getError();gl.blendEquationSeparate(0x8007,0x8008);var e2=gl.getError();return e0===0x500&&x!==null&&e1===0&&e2===0;})()") == true,
        "309: W4 MIN/MAX need EXT_blend_minmax in 1.0");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.blendEquation(0x8007);var e0=gl.getError();gl.blendEquationSeparate(0x8008,0x8007);var e1=gl.getError();return e0===0&&e1===0;})()") == true,
        "309: W4 MIN/MAX are core in 2.0");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var f=gl.createFramebuffer();gl.bindFramebuffer(gl.FRAMEBUFFER,f);gl.framebufferTexture2D(gl.FRAMEBUFFER,0x8CE1,gl.TEXTURE_2D,null,0);var e0=gl.getError();var x=gl.getExtension('WEBGL_draw_buffers');gl.framebufferTexture2D(gl.FRAMEBUFFER,0x8CE1,gl.TEXTURE_2D,null,0);var e1=gl.getError();gl.framebufferRenderbuffer(gl.FRAMEBUFFER,0x8CE1,gl.RENDERBUFFER,null);var e2=gl.getError();return e0===0x500&&x!==null&&e1===0&&e2===0;})()") == true,
        "309: W4 COLOR_ATTACHMENT1 needs WEBGL_draw_buffers in 1.0");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var f=gl.createFramebuffer();gl.bindFramebuffer(gl.FRAMEBUFFER,f);gl.framebufferTexture2D(gl.FRAMEBUFFER,0x8CE1,gl.TEXTURE_2D,null,0);var e0=gl.getError();gl.framebufferRenderbuffer(gl.FRAMEBUFFER,0x8CE1,gl.RENDERBUFFER,null);var e1=gl.getError();return e0===0&&e1===0;})()") == true,
        "309: W4 extra color attachments are core in 2.0");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.texImage2D(gl.TEXTURE_2D,0,0x1902,4,4,0,0x1902,0x1403,null);var e0=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,0x84F9,4,4,0,0x84F9,0x84FA,null);var e1=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,0x1908,4,4,0,0x1908,0x1405,null);var e2=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,0x8C42,4,4,0,0x8C42,0x1401,null);var e3=gl.getError();return e0===0x500&&e1===0x500&&e2===0x500&&e3===0x500;})()") == true,
        "309: W4 depth, stencil, uint and sRGB uploads stay gated in 1.0");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var x=gl.getExtension('WEBGL_depth_texture');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.texImage2D(gl.TEXTURE_2D,0,0x84F9,4,4,0,0x84F9,0x84FA,null);var e0=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,0x8C43,4,4,0,0x8C43,0x1401,null);var e1=gl.getError();return x!==null&&e0===0x500&&e1===0x500;})()") == true,
        "309: W4 extensions do not leak stencil teximage or sized sRGB into 1.0");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var dc=gl.DEPTH_COMPONENT;var ds=gl.DEPTH_STENCIL;var r=gl.createRenderbuffer();gl.bindRenderbuffer(gl.RENDERBUFFER,r);var eb=gl.getError();gl.renderbufferStorage(gl.RENDERBUFFER,0x84F9,4,4);var e=gl.getError();return dc+'/'+ds+'/'+(r!==null)+'/'+eb+'/'+e;})()")
        == "6402/34041/true/0/1280",
        "309: W4 DEPTH_STENCIL storage validates, then stops at this driver");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.texStorage2D(gl.TEXTURE_2D,1,0x8C43,4,4);return gl.getError()===0;})()") == true,
        "309: W4 sized sRGB storage is core in 2.0");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var x=gl.getExtension('WEBGL_depth_texture');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.texImage2D(gl.TEXTURE_2D,0,gl.DEPTH_COMPONENT,4,4,0,gl.DEPTH_COMPONENT,0x1403,null);var e0=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,gl.DEPTH_COMPONENT,4,4,0,gl.DEPTH_COMPONENT,0x1403,new Uint8Array(32));var e1=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,0x1908,4,4,0,0x1908,0x1406,null);var e2=gl.getError();return (x!==null)+'/'+x.UNSIGNED_INT_24_8_WEBGL+'/'+e0+'/'+e1+'/'+e2;})()")
        == "true/34042/0/0/1280",
        "309: W4 DEPTH_COMPONENT uploads land with the extension");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var x=gl.getExtension('EXT_sRGB');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.texImage2D(gl.TEXTURE_2D,0,x.SRGB_ALPHA_EXT,4,4,0,x.SRGB_ALPHA_EXT,0x1401,null);var e0=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,x.SRGB_ALPHA_EXT,4,4,0,x.SRGB_ALPHA_EXT,0x1401,new Uint8Array(64));var e1=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,x.SRGB_EXT,4,4,0,x.SRGB_EXT,0x1401,new Uint8Array(48));var e2=gl.getError();return (x!==null)+'/'+x.SRGB_EXT+'/'+x.SRGB_ALPHA_EXT+'/'+x.SRGB8_ALPHA8_EXT+'/'+e0+'/'+e1+'/'+e2;})()")
        == "true/35904/35906/35907/0/0/0",
        "309: W4 sRGB uploads land with the extension");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.texImage2D(gl.TEXTURE_2D,0,0x1902,4,4,0,0x1902,0x1405,null);var e0=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,0x1902,4,4,0,0x1902,0x1403,new Uint8Array(32));var e1=gl.getError();return e0+'/'+e1;})()")
        == "0/0",
        "309: W4 DEPTH_COMPONENT is core 2.0 texture format");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var s=gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE,0);var r0=gl.clientWaitSync(s,0,0);var e0=gl.getError();gl.deleteSync(s);return (r0===gl.ALREADY_SIGNALED||r0===gl.TIMEOUT_EXPIRED||r0===gl.CONDITION_SATISFIED)&&e0===0;})()") == true,
        "309: W5 clientWaitSync polls with zero and never fails the wait");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var s=gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE,0);var r=gl.clientWaitSync(s,1,0);var e0=gl.getError();gl.deleteSync(s);var s2=gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE,0);gl.deleteSync(s2);var r2=gl.clientWaitSync(s2,0,0);var e1=gl.getError();return r===gl.WAIT_FAILED&&e0===0x501&&r2===gl.WAIT_FAILED&&e1===0x502;})()") == true,
        "309: W5 bad flags and deleted syncs fail the wait with errors");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var n=null;try{gl.clientWaitSync(null,0,0);}catch(e){n=e.name;}var n2=null;try{gl.clientWaitSync({},0,0);}catch(e){n2=e.name;}return n==='TypeError'&&n2==='TypeError'&&gl.getError()===0;})()") == true,
        "309: W5 non-sync wait arguments throw TypeError without error");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var bad=gl.fenceSync(0,0);var e0=gl.getError();var s=gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE,0);var t0=gl.getSyncParameter(s,gl.OBJECT_TYPE);var cnd=gl.getSyncParameter(s,gl.SYNC_CONDITION);var fl=gl.getSyncParameter(s,gl.SYNC_FLAGS);var st=gl.getSyncParameter(s,gl.SYNC_STATUS);var e1=gl.getError();var bp=gl.getSyncParameter(s,0);var e2=gl.getError();gl.deleteSync(s);var dp=gl.getSyncParameter(s,gl.OBJECT_TYPE);var e3=gl.getError();gl.deleteSync(s);var e4=gl.getError();return bad===null&&e0===0x500&&t0===gl.SYNC_FENCE&&cnd===gl.SYNC_GPU_COMMANDS_COMPLETE&&fl===0&&(st===gl.SIGNALED||st===gl.UNSIGNALED)&&e1===0&&bp===null&&e2===0x500&&dp===null&&e3===0x502&&e4===0;})()") == true,
        "309: W5 sync parameters answer, reject, and retire with errors");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.texImage2D(gl.TEXTURE_2D,0,0x8058,4,4,0,0x1908,0x1401,new Uint8Array(64));var e0=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,0x8058,4,4,0,0x1908,0x1401,null);var e1=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,0x8058,4,4,0,0x1908,0x1406,new Uint8Array(64));var e2=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,0x8229,4,4,0,0x1908,0x1401,new Uint8Array(16));var e3=gl.getError();return e0+'/'+e1+'/'+e2+'/'+e3;})()")
        == "0/0/1280/1282",
        "309: W8 sized 2D uploads land, mistyped and short ones fail");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);var b=gl.createBuffer();gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER,b);var eb=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,0x1908,4,4,0,0x1908,0x1401,new Uint8Array(64));var e0=gl.getError();return eb+'/'+e0;})()")
        == "1280/0",
        "309: W8 1.0 refuses the unpack bind; the read clears the flag");
    Check((double?)glView.Evaluate("(function(){var c2=document.createElement('canvas');document.body.appendChild(c2);var h=c2.getContext('webgl2');var u=h.createTexture();h.bindTexture(h.TEXTURE_2D,u);var b=h.createBuffer();h.bindBuffer(h.PIXEL_UNPACK_BUFFER,b);h.bufferData(h.PIXEL_UNPACK_BUFFER,64,h.STATIC_DRAW);h.texImage2D(h.TEXTURE_2D,0,0x1908,4,4,0,0x1908,0x1401,new Uint8Array(64));return h.getError();})()") == 1282,
        "309: W8 client data with a bound unpack buffer is invalid");
    Check((string?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_2D,t);gl.texImage2D(gl.TEXTURE_2D,0,0x1908,4,4,0,0x1908,0x1401,new Uint8Array(64),0);var e0=gl.getError();gl.texImage2D(gl.TEXTURE_2D,0,0x1908,4,4,0,0x1908,0x1401,new Uint8Array(64),64);var e1=gl.getError();gl.texSubImage2D(gl.TEXTURE_2D,0,0,0,4,4,0x1908,0x1401,new Uint8Array(64),0);var e2=gl.getError();var c2=document.createElement('canvas');document.body.appendChild(c2);var h=c2.getContext('webgl2');var u=h.createTexture();h.bindTexture(h.TEXTURE_2D,u);h.texImage2D(h.TEXTURE_2D,0,0x8058,4,4,0,0x1908,0x1401,new Uint8Array(64),0);var e3=h.getError();return e0+'/'+e1+'/'+e2+'/'+e3;})()")
        == "0/1282/0/0",
        "309: W8 2D source offsets are honored, short ones fail");
    Check((double?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var t=gl.createTexture();gl.bindTexture(gl.TEXTURE_3D,t);var b=gl.createBuffer();gl.bindBuffer(gl.PIXEL_UNPACK_BUFFER,b);gl.bufferData(gl.PIXEL_UNPACK_BUFFER,64,gl.STATIC_DRAW);gl.texImage3D(gl.TEXTURE_3D,0,0x8058,4,4,1,0,0x1908,0x1401,new Uint8Array(64));return gl.getError();})()") == 1282,
        "309: W8 3D client data with a bound unpack buffer is invalid");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var v=gl.getParameter(0x8CDF);var e0=gl.getError();var v2=gl.getParameter(0x8824);var e1=gl.getError();var x=gl.getExtension('WEBGL_draw_buffers');var w=gl.getParameter(x.MAX_COLOR_ATTACHMENTS_WEBGL);var e2=gl.getError();var w2=gl.getParameter(x.MAX_DRAW_BUFFERS_WEBGL);var e3=gl.getError();return v===null&&e0===0x500&&v2===null&&e1===0x500&&x!==null&&x.MAX_COLOR_ATTACHMENTS_WEBGL===0x8CDF&&x.MAX_DRAW_BUFFERS_WEBGL===0x8824&&w>=1&&w2>=1&&e2===0&&e3===0;})()") == true,
        "309: W8 MAX queries ride the draw-buffers extension in 1.0");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var v=gl.getParameter(0x8CDF);var e0=gl.getError();var v2=gl.getParameter(0x8824);var e1=gl.getError();return v>=1&&v2>=1&&e0===0&&e1===0;})()") == true,
        "309: W8 MAX queries are core in 2.0");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');gl.enable(gl.RASTERIZER_DISCARD);var e0=gl.getError();gl.disable(gl.RASTERIZER_DISCARD);var e1=gl.getError();var c1=document.createElement('canvas');document.body.appendChild(c1);var g1=c1.getContext('webgl');g1.enable(0x8C89);var e2=g1.getError();return e0===0&&e1===0&&e2===0x500;})()") == true,
        "309: GATE RASTERIZER_DISCARD enables in 2.0, stays out of 1.0");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl2');var b=gl.createBuffer();gl.bindBuffer(gl.COPY_READ_BUFFER,b);var q=gl.getParameter(gl.COPY_READ_BUFFER_BINDING);var e0=gl.getError();gl.bindBuffer(gl.COPY_WRITE_BUFFER,b);var q2=gl.getParameter(gl.COPY_WRITE_BUFFER_BINDING);var e1=gl.getError();return gl.isBuffer(q)&&gl.isBuffer(q2)&&e0===0&&e1===0;})()") == true,
        "309: GATE copy-buffer bindings answer the bound buffer");
    Check((bool?)glView.Evaluate("(function(){var c=document.createElement('canvas');document.body.appendChild(c);var gl=c.getContext('webgl');var v=gl.getParameter(0x1F03);var e0=gl.getError();var m=gl.getParameter(0x9247);var e1=gl.getError();var c2=document.createElement('canvas');document.body.appendChild(c2);var h=c2.getContext('webgl2');var v2=h.getParameter(0x1F03);var e2=h.getError();var m2=h.getParameter(0x9247);var e3=h.getError();return v===null&&e0===0x500&&m===null&&e1===0x500&&v2===null&&e2===0x500&&(typeof m2==='number')&&e3===0;})()") == true,
        "309: GATE removed and versioned pnames stay rejected");
    Console.WriteLine("Browser webgl-conformance checks passed");
}
else Console.WriteLine("skip: lexbor or JSC unavailable - webgl-conformance checks not run");
    }
}
