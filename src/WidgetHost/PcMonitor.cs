using System.Runtime.InteropServices;
using WidgetCore;
using Windows.System.Diagnostics;

namespace WidgetHost;

internal static class PcMonitor
{
    private const uint AsDouble = 0x200;

    public static Snapshot Sample(bool gpu)
    {
        var usage = new PcUsage(32, gpu ? 54 : null, 16UL << 30, 6UL << 30);
        return usage.Reading(gpu, null, PcImage.Draw(usage, gpu));
    }

    public static Task<Snapshot> Read(bool gpu, bool image, CancellationToken token) => Task.Run(async () =>
    {
        nint query = 0, processor = 0, graphics = 0;
        try
        {
            // GetSystemTimes covers only the current processor group on larger PCs.
            bool grouped = GetActiveProcessorGroupCount() > 1;
            bool opened = (grouped || gpu) && PdhOpenQueryW(0, 0, out query) == 0;
            if (grouped && (!opened || PdhAddEnglishCounterW(query, @"\Processor Information(_Total)\% Processor Time", 0, out processor) != 0))
                throw new InvalidDataException("Windows could not measure CPU usage across all processor groups.");
            bool measuringGpu = gpu && opened &&
                PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", 0, out graphics) == 0;
            bool started = (grouped || measuringGpu) && PdhCollectQueryData(query) == 0;
            var before = grouped ? default : CpuTimes();
            await Task.Delay(1000, token);
            var after = grouped ? default : CpuTimes();
            bool measured = started && PdhCollectQueryData(query) == 0;
            double cpu;
            if (grouped)
            {
                if (!measured || PdhGetFormattedCounterValue(processor, AsDouble, 0, out var total) != 0 ||
                    total.Status > 1 || total.Value is not (>= 0 and <= 100))
                    throw new InvalidDataException("No current CPU measurement across all processor groups.");
                cpu = total.Value;
            }
            else cpu = PcUsage.ProcessorLoad(after.Idle - before.Idle, after.Kernel - before.Kernel, after.User - before.User);
            double? load = measuringGpu && measured ? ReadGpu(graphics) : null;
            var memory = SystemDiagnosticInfo.GetForCurrentSystem().MemoryUsage.GetReport();
            if (memory.TotalPhysicalSizeInBytes == 0 || memory.AvailableSizeInBytes > memory.TotalPhysicalSizeInBytes)
                throw new InvalidDataException("No current RAM measurement.");
            var usage = new PcUsage(cpu, load, memory.TotalPhysicalSizeInBytes, memory.AvailableSizeInBytes);
            return usage.Reading(gpu, DateTimeOffset.UtcNow, image ? PcImage.Draw(usage, gpu) : null);
        }
        catch (InvalidDataException e) { return Snapshot.Failure(e.Message); }
        catch (Exception e) when (e is ExternalException or UnauthorizedAccessException or ArgumentException)
        {
            System.Diagnostics.Trace.TraceWarning("PC meter unavailable: {0:X8}", e.HResult);
            return Snapshot.Failure("Windows could not read PC usage.");
        }
        finally
        {
            if (query != 0) PdhCloseQuery(query);
        }
    }, token);

    private static (long Idle, long Kernel, long User) CpuTimes() =>
        GetSystemTimes(out long idle, out long kernel, out long user)
            ? (idle, kernel, user) : throw new InvalidDataException("Windows could not read CPU usage.");

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterValue
    {
        public uint Status;
        public double Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem
    {
        public nint Name;
        public CounterValue Reading;
    }

    private static double? ReadGpu(nint counter)
    {
        const uint moreData = 0x800007D2;
        uint size = 0;
        if (PdhGetFormattedCounterArrayW(counter, AsDouble, ref size, out _, 0) != moreData ||
            size is 0 or > 16 * 1024 * 1024) return null;
        int stride = Marshal.SizeOf<CounterItem>();
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArrayW(counter, AsDouble, ref size, out uint count, buffer) != 0 ||
                count > size / stride) return null;
            var samples = new List<(string, double)>((int)count);
            for (int i = 0; i < count; i++)
            {
                var item = Marshal.PtrToStructure<CounterItem>(buffer + i * stride);
                if (item.Reading.Status is 0 or 1 && Marshal.PtrToStringUni(item.Name) is string name)
                    samples.Add((name, item.Reading.Value));
            }
            return PcUsage.BusiestGpuEngine(samples);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("kernel32.dll")]
    private static extern ushort GetActiveProcessorGroupCount();
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhOpenQueryW(nint source, nuint data, out nint query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint PdhAddEnglishCounterW(nint query, string path, nuint data, out nint counter);
    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);
    [DllImport("pdh.dll")]
    private static extern uint PdhGetFormattedCounterValue(nint counter, uint format, nint type, out CounterValue value);
    [DllImport("pdh.dll", ExactSpelling = true)]
    private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint size, out uint count, nint items);
    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
}
