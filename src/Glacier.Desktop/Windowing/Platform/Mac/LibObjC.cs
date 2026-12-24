namespace Glacier.Desktop.Windowing.Platform.Mac;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

internal static unsafe partial class LibObjC
{
    private const string DllName = "/usr/lib/libobjc.A.dylib";
    private const string AppKitFramework = "/System/Library/Frameworks/AppKit.framework/AppKit";
    private const string QuartzCoreFramework = "/System/Library/Frameworks/QuartzCore.framework/QuartzCore";
    private const string FoundationFramework = "/System/Library/Frameworks/Foundation.framework/Foundation";

    [StructLayout(LayoutKind.Sequential)]
    public struct CGPoint
    {
        public double X;
        public double Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CGSize
    {
        public double Width;
        public double Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NSRect
    {
        public CGPoint Origin;
        public CGSize Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MTLOrigin
    {
        public nuint X;
        public nuint Y;
        public nuint Z;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MTLSize
    {
        public nuint Width;
        public nuint Height;
        public nuint Depth;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MTLRegion
    {
        public MTLOrigin Origin;
        public MTLSize Size;
    }

    public static void EnsureFrameworksLoaded()
    {
        NativeLibrary.TryLoad(FoundationFramework, out _);
        NativeLibrary.TryLoad(AppKitFramework, out _);
        NativeLibrary.TryLoad(QuartzCoreFramework, out _);
    }

    public static IntPtr CreateNSString(string text)
    {
        IntPtr cls = objc_getClass("NSString");
        IntPtr sel = sel_registerName("stringWithUTF8String:");
        int byteCount = Encoding.UTF8.GetByteCount(text) + 1;
        if (byteCount <= 256)
        {
            Span<byte> buf = stackalloc byte[byteCount];
            int written = Encoding.UTF8.GetBytes(text, buf);
            buf[written] = 0;
            fixed (byte* p = buf)
                return objc_msgSend_Utf8(cls, sel, p);
        }

        byte[] heap = new byte[byteCount];
        int n = Encoding.UTF8.GetBytes(text, heap);
        heap[n] = 0;
        fixed (byte* p = heap)
            return objc_msgSend_Utf8(cls, sel, p);
    }

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr objc_getClass(string name);

    [LibraryImport(DllName, StringMarshalling = StringMarshalling.Utf8)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr sel_registerName(string name);

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr objc_autoreleasePoolPush();

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void objc_autoreleasePoolPop(IntPtr pool);

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr objc_retain(IntPtr obj);

    [LibraryImport(DllName)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void objc_release(IntPtr obj);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr objc_msgSend(IntPtr self, IntPtr op);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr objc_msgSend(IntPtr self, IntPtr op, IntPtr arg1);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr objc_msgSend(IntPtr self, IntPtr op, nuint arg1);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr objc_msgSend(IntPtr self, IntPtr op, byte arg1);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr objc_msgSend_Utf8(IntPtr self, IntPtr op, byte* utf8);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void objc_msgSend_CGSize(IntPtr self, IntPtr op, CGSize size);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial NSRect objc_msgSend_NSRect(IntPtr self, IntPtr op);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial CGPoint objc_msgSend_CGPoint(IntPtr self, IntPtr op);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial double objc_msgSend_Double(IntPtr self, IntPtr op);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void objc_msgSend_DoubleArg(IntPtr self, IntPtr op, double value);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial ushort objc_msgSend_UShort(IntPtr self, IntPtr op);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial nuint objc_msgSend_ULong(IntPtr self, IntPtr op);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial byte objc_msgSend_Byte(IntPtr self, IntPtr op);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr objc_msgSend_NextEvent(
        IntPtr self,
        IntPtr op,
        nuint mask,
        IntPtr expiration,
        IntPtr mode,
        byte dequeue);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial IntPtr objc_msgSend_InitWindow(
        IntPtr self,
        IntPtr op,
        NSRect contentRect,
        nuint styleMask,
        nuint backing,
        byte defer);

    [LibraryImport(DllName, EntryPoint = "objc_msgSend")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void objc_msgSend_ReplaceRegion(
        IntPtr self,
        IntPtr op,
        MTLRegion region,
        nuint level,
        IntPtr pixelBytes,
        nuint bytesPerRow);
}
