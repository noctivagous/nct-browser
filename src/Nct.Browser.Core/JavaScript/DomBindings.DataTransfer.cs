using System.Runtime.InteropServices;
using Nct.Layout.Browser;

namespace Nct.Browser.Core.JavaScript;

internal sealed partial class DomBindings
{
    // ---- DataTransfer + FileList + input.files (FileAPI, F3) -----
    //
    // The punctuation file drives submission through a DataTransfer
    // (items.add -> files -> fileInput.files) and reads
    // files[0].name plus the fakepath .value. FileList is a
    // snapshot wrapper: length, item(), and indexed properties
    // baked at creation. Chosen files live engine-side per
    // control (the bridge has no files facet); form construction
    // and submission read them from there.

    private IntPtr fileListClass;
    private IntPtr dataTransferClass;
    private IntPtr dataTransferItemsClass;

    private readonly Dictionary<string, List<BlobState>> inputFiles = new(StringComparer.Ordinal);

    private sealed class FileListHolder(List<BlobState> files, DomBindings bindings)
    {
        public List<BlobState> Files = files;
        public DomBindings Bindings = bindings;
    }

    private sealed class DataTransferState
    {
        public required DomBindings Bindings;
        public List<BlobState> Files = [];
        public IntPtr ItemsObj;
    }

    private sealed class DataTransferHolder(DataTransferState state) { public DataTransferState State = state; }

    private void InstallDataTransfer()
    {
        fileListClass = CreateClass("NctFileList",
            [("length", GetFileListLength, null, 2)],
            [("item", CallFileListItem, 0)]);
        dataTransferItemsClass = CreateClass("NctDataTransferItems", [],
            [("add", CallDataTransferItemAdd, 0)]);
        dataTransferClass = CreateClass("NctDataTransfer",
            [("items", GetDataTransferItems, null, 2), ("files", GetDataTransferFiles, null, 2)],
            []);
        SetGlobal("__nctMakeDataTransfer", MakeHostFunction("makeDataTransfer"));
        var ctor = EvaluateFunction("(function DataTransfer(){"
            + " if (!new.target) throw new TypeError(\"Constructor DataTransfer requires 'new' operator.\");"
            + " var o = __nctMakeDataTransfer(); Object.setPrototypeOf(o, new.target.prototype); return o; })");
        var proto = ClassProtoOf(dataTransferClass);
        SetProp(ctor, "prototype", proto);
        SetProp(proto, "constructor", ctor);
        RunScript("DataTransfer.prototype[Symbol.toStringTag] = 'DataTransfer';");
        SetGlobal("DataTransfer", ctor);
    }

    /// <summary>Wraps one stored blob as a File (named) or a Blob.</summary>
    private IntPtr EntryBlobToFileObject(IntPtr ctx, BlobState blob)
    {
        if (blob.Name is null) return MakeBlobJsObject(blob.Data, blob.Type);
        var obj = JSObjectMake(ctx, fileClass, GCHandle.ToIntPtr(GCHandle.Alloc(new FileHolder(blob, this))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private IntPtr MakeFileListObject(List<BlobState> files)
    {
        var obj = JSObjectMake(context, fileListClass, GCHandle.ToIntPtr(GCHandle.Alloc(new FileListHolder(files, this))));
        JSValueProtect(context, obj);
        SetProp(obj, "length", JSValueMakeNumber(context, files.Count));
        for (var i = 0; i < files.Count; i++)
            SetProp(obj, i.ToString(), EntryBlobToFileObject(context, files[i]));
        return obj;
    }

    private static FileListHolder? FileListOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as FileListHolder;
    }

    private static IntPtr GetFileListLength(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        return JSValueMakeNumber(ctx, FileListOf(obj)?.Files.Count ?? 0);
    }

    private static IntPtr CallFileListItem(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var holder = FileListOf(thisObject);
        if (holder is null || count < 1) return JSValueMakeNull(ctx);
        var index = (int)JSValueToNumber(ctx, ReadArg(arguments, 0), out _);
        if (index < 0 || index >= holder.Files.Count) return JSValueMakeNull(ctx);
        return holder.Bindings.EntryBlobToFileObject(ctx, holder.Files[index]);
    }

    private IntPtr MakeDataTransferObject(IntPtr ctx)
    {
        var state = new DataTransferState { Bindings = this };
        var obj = JSObjectMake(ctx, dataTransferClass, GCHandle.ToIntPtr(GCHandle.Alloc(new DataTransferHolder(state))));
        JSValueProtect(ctx, obj);
        return obj;
    }

    private static DataTransferHolder? DataTransferOf(IntPtr obj)
    {
        var priv = JSObjectGetPrivate(obj);
        return priv == IntPtr.Zero ? null : GCHandle.FromIntPtr(priv).Target as DataTransferHolder;
    }

    private static IntPtr GetDataTransferItems(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var holder = DataTransferOf(obj);
        if (holder is null) return JSValueMakeUndefined(ctx);
        if (holder.State.ItemsObj == IntPtr.Zero)
        {
            var items = JSObjectMake(ctx, holder.State.Bindings.dataTransferItemsClass,
                GCHandle.ToIntPtr(GCHandle.Alloc(new DataTransferHolder(holder.State))));
            JSValueProtect(ctx, items);
            holder.State.ItemsObj = items;
        }
        return holder.State.ItemsObj;
    }

    private static IntPtr GetDataTransferFiles(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var holder = DataTransferOf(obj);
        if (holder is null) return JSValueMakeUndefined(ctx);
        return holder.State.Bindings.MakeFileListObject(holder.State.Files);
    }

    private static IntPtr CallDataTransferItemAdd(IntPtr ctx, IntPtr function, IntPtr thisObject, nuint count, IntPtr arguments, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var holder = DataTransferOf(thisObject);
        if (holder is null || count < 1) return JSValueMakeUndefined(ctx);
        var arg = ReadArg(arguments, 0);
        if (BlobOf(ctx, arg) is not { } blob) return JSValueMakeUndefined(ctx);
        holder.State.Files.Add(new BlobState { Data = blob.Data, Type = blob.Type, Name = blob.Name ?? "blob", LastModified = blob.LastModified });
        return JSValueMakeUndefined(ctx);
    }

    private static bool IsFileInput(BrowserDocument.Node node) =>
        node.Kind == BrowserNodeKind.Element && node.Name is { } tag
        && tag.Equals("input", StringComparison.OrdinalIgnoreCase)
        && (node.GetAttribute("type") ?? "text").Equals("file", StringComparison.OrdinalIgnoreCase);

    private static IntPtr GetInputFiles(IntPtr ctx, IntPtr obj, IntPtr propertyName, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsFileInput(target.Node)) return JSValueMakeNull(ctx);
        var key = target.Bindings.ControlKeyOf(target);
        var files = target.Bindings.inputFiles.TryGetValue(key, out var chosen) ? chosen : [];
        return target.Bindings.MakeFileListObject(files);
    }

    private static bool SetInputFiles(IntPtr ctx, IntPtr obj, IntPtr propertyName, IntPtr value, out IntPtr exception)
    {
        exception = IntPtr.Zero;
        var target = TargetOf(obj);
        if (target is null || !IsFileInput(target.Node)) return true;
        if (JSValueIsNull(ctx, value) || JSValueIsUndefined(ctx, value))
        {
            target.Bindings.inputFiles.Remove(target.Bindings.ControlKeyOf(target));
            target.Bindings.SetLiveValue(target.Node, "");
            return true;
        }
        if (FileListOf(value) is not { } list)
        {
            exception = target.Bindings.MakeNamedError("TypeError", "The files value is not a FileList.");
            return false;
        }
        target.Bindings.inputFiles[target.Bindings.ControlKeyOf(target)] = [.. list.Files];
        // Selecting files updates the displayed value to the
        // fakepath of the first file (or empties it).
        var first = list.Files.Count > 0 ? list.Files[0].Name : null;
        target.Bindings.SetLiveValue(target.Node,
            string.IsNullOrEmpty(first) ? "" : FakePathOf(first));
        return true;
    }

    /// <summary>The fakepath transform for file inputs (F3): a
    /// non-empty value keeps only the final path component under
    /// C:\fakepath\.</summary>
    internal static string FakePathOf(string value)
    {
        var slash = value.LastIndexOfAny(['/', '\\']);
        return "C:\\fakepath\\" + (slash >= 0 ? value.Substring(slash + 1) : value);
    }
}
