using System;
using System.Runtime.InteropServices;

namespace ZipRar.Previewer.COM
{
    [StructLayout(LayoutKind.Sequential)]
    public struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct NativeMessage
    {
        public IntPtr HWnd; public uint Message; public UIntPtr WParam; public IntPtr LParam;
        public uint Time; public int X; public int Y;
    }

    [ComVisible(true), Guid("8895B1C6-B41F-4C1C-A562-0D564250836F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPreviewHandler
    {
        void SetWindow(IntPtr hwnd, ref NativeRect rect);
        void SetRect(ref NativeRect rect);
        void DoPreview();
        void Unload();
        void SetFocus();
        void QueryFocus(out IntPtr hwnd);
        [PreserveSig]
        int TranslateAccelerator(ref NativeMessage message);
    }

    [ComVisible(true), Guid("B824B49D-22AC-4161-AC8A-9916E8FA3F7F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IInitializeWithStream
    {
        void Initialize(System.Runtime.InteropServices.ComTypes.IStream stream, uint mode);
    }
}
