using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.Widgets.Providers;
using WinRT;

namespace WidgetHost;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args is [CopilotConsole.Argument])
        {
            CopilotConsole.Serve();
            return;
        }
        ComWrappersSupport.InitializeComWrappers();
        if (args.Contains("--provider"))
        {
            Task.Run(RunProvider).GetAwaiter().GetResult();
            return;
        }
        Application.Start(initialization =>
        {
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }

    private static void RunProvider()
    {
        var provider = new BoardProvider();
        var factory = new Factory(provider);
        Marshal.ThrowExceptionForHR(CoRegisterClassObject(typeof(BoardProvider).GUID, factory, 4, 1, out uint cookie));
        try { provider.Run(); }
        finally
        {
            Marshal.ThrowExceptionForHR(CoRevokeClassObject(cookie));
            GC.KeepAlive(factory);
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoRegisterClassObject([MarshalAs(UnmanagedType.LPStruct)] Guid clsid,
        [MarshalAs(UnmanagedType.IUnknown)] object factory, uint context, uint flags, out uint cookie);
    [DllImport("ole32.dll")]
    private static extern int CoRevokeClassObject(uint cookie);

    [ComImport, Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IClassFactory
    {
        [PreserveSig] int CreateInstance(nint outer, ref Guid iid, out nint result);
        [PreserveSig] int LockServer(bool locked);
    }

    [ComVisible(true)]
    private sealed class Factory(BoardProvider provider) : IClassFactory
    {
        public int CreateInstance(nint outer, ref Guid iid, out nint result)
        {
            result = 0;
            if (outer != 0) return unchecked((int)0x80040110);
            nint pointer = 0;
            try
            {
                pointer = MarshalInspectable<IWidgetProvider>.FromManaged(provider);
                return Marshal.QueryInterface(pointer, in iid, out result);
            }
            catch (Exception error) { return Marshal.GetHRForException(error); }
            finally { if (pointer != 0) Marshal.Release(pointer); }
        }

        public int LockServer(bool locked) => 0;
    }
}
