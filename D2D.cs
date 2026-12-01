// i6 Link - SPDX-License-Identifier: GPL-3.0-or-later - authors: AUTHORS.txt
// Minimal Direct2D + DirectWrite interop (built into Windows): GPU drawing with v-sync.
// Only the methods the program calls are typed; other vtable slots are placeholders (_xx) that
// keep the order. COM pointers are passed as IntPtr to avoid interface marshaling surprises.
using System;
using System.Runtime.InteropServices;

namespace D2D
{
    [StructLayout(LayoutKind.Sequential)] public struct PointF { public float X, Y; public PointF(float x, float y) { X = x; Y = y; } }
    [StructLayout(LayoutKind.Sequential)] public struct RectF { public float L, T, R, B; public RectF(float l, float t, float r, float b) { L = l; T = t; R = r; B = b; } }
    [StructLayout(LayoutKind.Sequential)] public struct ColorF { public float R, G, B, A; public ColorF(float r, float g, float b, float a) { R = r; G = g; B = b; A = a; } }
    [StructLayout(LayoutKind.Sequential)] public struct RoundedRect { public RectF Rect; public float RX, RY; }
    [StructLayout(LayoutKind.Sequential)] public struct Ellipse { public PointF P; public float RX, RY; }
    [StructLayout(LayoutKind.Sequential)] public struct Matrix { public float M11, M12, M21, M22, DX, DY;
        public static Matrix Translation(float x, float y) { return new Matrix { M11 = 1, M22 = 1, DX = x, DY = y }; }
        public static readonly Matrix Identity = new Matrix { M11 = 1, M22 = 1 }; }
    [StructLayout(LayoutKind.Sequential)] public struct SizeU { public uint W, H; }
    [StructLayout(LayoutKind.Sequential)] public struct PixelFormat { public int Format, AlphaMode; }
    [StructLayout(LayoutKind.Sequential)] public struct RenderTargetProperties { public int Type; public PixelFormat PixelFormat; public float DpiX, DpiY; public int Usage, MinLevel; }
    [StructLayout(LayoutKind.Sequential)] public struct HwndRenderTargetProperties { public IntPtr Hwnd; public SizeU PixelSize; public int PresentOptions; }
    [StructLayout(LayoutKind.Sequential)] public struct GradientStop { public float Position; public ColorF Color; }
    [StructLayout(LayoutKind.Sequential)] public struct LinearProps { public PointF Start, End; }
    [StructLayout(LayoutKind.Sequential)] public struct RadialProps { public PointF Center, OriginOffset; public float RX, RY; }
    [StructLayout(LayoutKind.Sequential)] public struct BitmapProperties { public PixelFormat PixelFormat; public float DpiX, DpiY; }

    [ComImport, Guid("06152247-6f50-465a-9245-118bfd3b6007"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFactory
    {
        [PreserveSig] int ReloadSystemMetrics();
        [PreserveSig] void GetDesktopDpi(out float x, out float y);
        void _CreateRectangleGeometry(); void _CreateRoundedRectangleGeometry(); void _CreateEllipseGeometry(); void _CreateGeometryGroup(); void _CreateTransformedGeometry();
        [PreserveSig] int CreatePathGeometry(out IntPtr geometry);
        void _CreateStrokeStyle(); void _CreateDrawingStateBlock(); void _CreateWicBitmapRenderTarget();
        [PreserveSig] int CreateHwndRenderTarget(ref RenderTargetProperties rt, ref HwndRenderTargetProperties hwnd, out IntPtr target);
    }

    // ID2D1RenderTarget (also used for the bitmap render targets)
    [ComImport, Guid("2cd90694-12e2-11dc-9fed-001143a055f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IRenderTarget
    {
        void _GetFactory();
        [PreserveSig] int CreateBitmap(SizeU size, IntPtr src, uint pitch, ref BitmapProperties props, out IntPtr bitmap);
        void _CreateBitmapFromWicBitmap(); void _CreateSharedBitmap(); void _CreateBitmapBrush();
        [PreserveSig] int CreateSolidColorBrush(ref ColorF color, IntPtr props, out IntPtr brush);
        [PreserveSig] int CreateGradientStopCollection([In, MarshalAs(UnmanagedType.LPArray)] GradientStop[] stops, uint count, int gamma, int extend, out IntPtr collection);
        [PreserveSig] int CreateLinearGradientBrush(ref LinearProps p, IntPtr props, IntPtr collection, out IntPtr brush);
        [PreserveSig] int CreateRadialGradientBrush(ref RadialProps p, IntPtr props, IntPtr collection, out IntPtr brush);
        [PreserveSig] int CreateCompatibleRenderTarget(IntPtr desiredSize, IntPtr desiredPixelSize, IntPtr pixelFormat, int options, out IntPtr target);
        void _CreateLayer(); void _CreateMesh();
        [PreserveSig] void DrawLine(PointF a, PointF b, IntPtr brush, float width, IntPtr style);
        [PreserveSig] void DrawRectangle(ref RectF r, IntPtr brush, float width, IntPtr style);
        [PreserveSig] void FillRectangle(ref RectF r, IntPtr brush);
        [PreserveSig] void DrawRoundedRectangle(ref RoundedRect r, IntPtr brush, float width, IntPtr style);
        [PreserveSig] void FillRoundedRectangle(ref RoundedRect r, IntPtr brush);
        [PreserveSig] void DrawEllipse(ref Ellipse e, IntPtr brush, float width, IntPtr style);
        [PreserveSig] void FillEllipse(ref Ellipse e, IntPtr brush);
        [PreserveSig] void DrawGeometry(IntPtr geometry, IntPtr brush, float width, IntPtr style);
        [PreserveSig] void FillGeometry(IntPtr geometry, IntPtr brush, IntPtr opacityBrush);
        void _FillMesh(); void _FillOpacityMask();
        [PreserveSig] void DrawBitmap(IntPtr bitmap, ref RectF dest, float opacity, int interpolation, IntPtr srcRect);
        [PreserveSig] void DrawText([MarshalAs(UnmanagedType.LPWStr)] string text, uint length, IntPtr format, ref RectF rect, IntPtr brush, int options, int measuring);
        void _DrawTextLayout(); void _DrawGlyphRun();
        [PreserveSig] void SetTransform(ref Matrix m);
        void _GetTransform();
        [PreserveSig] void SetAntialiasMode(int mode);
        void _GetAntialiasMode();
        [PreserveSig] void SetTextAntialiasMode(int mode);
        void _GetTextAntialiasMode(); void _SetTextRenderingParams(); void _GetTextRenderingParams(); void _SetTags(); void _GetTags(); void _PushLayer(); void _PopLayer();
        [PreserveSig] int Flush(IntPtr tag1, IntPtr tag2);
        void _SaveDrawingState(); void _RestoreDrawingState();
        [PreserveSig] void PushAxisAlignedClip(ref RectF r, int antialias);
        [PreserveSig] void PopAxisAlignedClip();
        [PreserveSig] void Clear(ref ColorF c);
        [PreserveSig] void BeginDraw();
        [PreserveSig] int EndDraw(IntPtr tag1, IntPtr tag2);
        void _GetPixelFormat();
        [PreserveSig] void SetDpi(float x, float y);
    }

    // ID2D1BitmapRenderTarget: 54 inherited slots, then GetBitmap
    [ComImport, Guid("2cd90695-12e2-11dc-9fed-001143a055f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IBitmapRenderTarget
    {
        void _00(); void _01(); void _02(); void _03(); void _04(); void _05(); void _06(); void _07(); void _08(); void _09();
        void _10(); void _11(); void _12(); void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19();
        void _20(); void _21(); void _22(); void _23(); void _24(); void _25(); void _26(); void _27(); void _28(); void _29();
        void _30(); void _31(); void _32(); void _33(); void _34(); void _35(); void _36(); void _37(); void _38(); void _39();
        void _40(); void _41(); void _42(); void _43(); void _44(); void _45(); void _46(); void _47(); void _48(); void _49();
        void _50(); void _51(); void _52(); void _53();
        [PreserveSig] int GetBitmap(out IntPtr bitmap);
    }

    [ComImport, Guid("2cd906a9-12e2-11dc-9fed-001143a055f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISolidColorBrush
    {
        void _GetFactory();
        [PreserveSig] void SetOpacity(float o);
        [PreserveSig] void SetTransform(ref Matrix m);
        void _GetOpacity(); void _GetTransform();
        [PreserveSig] void SetColor(ref ColorF c);
    }

    [ComImport, Guid("2cd906a5-12e2-11dc-9fed-001143a055f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPathGeometry
    {
        void _GetFactory();
        void _g0(); void _g1(); void _g2(); void _g3(); void _g4(); void _g5(); void _g6(); void _g7(); void _g8(); void _g9(); void _g10(); void _g11(); void _g12();
        [PreserveSig] int Open(out IntPtr sink);
    }

    [ComImport, Guid("2cd9069f-12e2-11dc-9fed-001143a055f9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IGeometrySink
    {
        [PreserveSig] void SetFillMode(int mode);
        [PreserveSig] void SetSegmentFlags(int flags);
        [PreserveSig] void BeginFigure(PointF start, int begin);
        void _AddLines(); void _AddBeziers();
        [PreserveSig] void EndFigure(int end);
        [PreserveSig] int Close();
        [PreserveSig] void AddLine(PointF p);
    }

    [ComImport, Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IDWriteFactory
    {
        void _GetSystemFontCollection(); void _CreateCustomFontCollection(); void _RegisterFontCollectionLoader(); void _UnregisterFontCollectionLoader();
        void _CreateFontFileReference(); void _CreateCustomFontFileReference(); void _CreateFontFace(); void _CreateRenderingParams();
        void _CreateMonitorRenderingParams(); void _CreateCustomRenderingParams(); void _RegisterFontFileLoader(); void _UnregisterFontFileLoader();
        [PreserveSig] int CreateTextFormat([MarshalAs(UnmanagedType.LPWStr)] string family, IntPtr collection, int weight, int style, int stretch, float size,
            [MarshalAs(UnmanagedType.LPWStr)] string locale, out IntPtr format);
    }

    [ComImport, Guid("9c906818-31d7-4fd3-a151-7c5e225db55a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ITextFormat
    {
        [PreserveSig] int SetTextAlignment(int a);
        [PreserveSig] int SetParagraphAlignment(int a);
        [PreserveSig] int SetWordWrapping(int w);
    }

    public static class Native
    {
        [DllImport("d2d1.dll")] public static extern int D2D1CreateFactory(int type, ref Guid riid, IntPtr options, out IntPtr factory);
        [DllImport("dwrite.dll")] public static extern int DWriteCreateFactory(int type, ref Guid riid, out IntPtr factory);
        public const int RecreateTarget = unchecked((int)0x8899000C);
        public static T As<T>(IntPtr p) { return (T)Marshal.GetTypedObjectForIUnknown(p, typeof(T)); }
        public static void Release(ref IntPtr p) { if (p != IntPtr.Zero) { Marshal.Release(p); p = IntPtr.Zero; } }
    }
}
