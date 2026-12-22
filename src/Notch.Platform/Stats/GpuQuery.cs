using System.Runtime.InteropServices;

namespace Notch.Platform.Stats;

public sealed partial class SystemStatsSampler
{
    /// <summary>
    /// The GPU's engines, read through a PDH query that stays open: only the one counter, "Utilization Percentage"
    /// of every "GPU Engine" instance, is collected, where reading the performance counter category reads every
    /// counter of every instance. Instances come and go with the programs using the GPU, so the sampler makes a
    /// fresh query every few seconds (see <see cref="ReadGpu"/>) to take in the new ones.
    /// </summary>
    private sealed unsafe partial class GpuQuery : IDisposable
    {
        private const string CounterPath = @"\GPU Engine(*)\Utilization Percentage";
        private const uint PdhFmtDouble = 0x00000200;

        // Values above 100 are kept, as CounterSample.Calculate keeps them; they are summed and clamped later.
        private const uint PdhFmtNoCap100 = 0x00008000;
        private const uint PdhMoreData = 0x800007D2;
        private const uint PdhNoData = 0x800007D5;
        private const uint PdhInvalidData = 0xC0000BC6;
        private const uint PdhCstatusValidData = 0;
        private const uint PdhCstatusNewData = 1;

        private readonly Dictionary<string, double> _byEngine = [];
        private nint _query;
        private nint _counter;
        private byte* _buffer;
        private uint _bufferSize;

        private GpuQuery(nint query, nint counter)
        {
            _query = query;
            _counter = counter;
        }

        ~GpuQuery() => Release();

        /// <summary>Opens the query and takes its first reading, the one the next is measured from; null when PDH will not.</summary>
        public static GpuQuery? TryOpen()
        {
            try
            {
                if (PdhOpenQueryW(null, 0, out nint query) != 0)
                {
                    return null;
                }

                if (PdhAddEnglishCounterW(query, CounterPath, 0, out nint counter) != 0)
                {
                    PdhCloseQuery(query);
                    return null;
                }

                var opened = new GpuQuery(query, counter);
                uint status = PdhCollectQueryData(query);
                if (status != 0 && status != PdhNoData)
                {
                    opened.Dispose();
                    return null;
                }

                return opened;
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
            {
                return null;
            }
        }

        /// <summary>
        /// The busiest engine type (3D, video decode, ...) summed over all processes since the last reading, from 0
        /// to 1; 0 when nothing could be measured yet. Null when PDH failed, and the query should be given up.
        /// </summary>
        public double? Read()
        {
            uint status = PdhCollectQueryData(_query);
            if (status == PdhNoData)
            {
                return 0;
            }

            if (status != 0)
            {
                return null;
            }

            uint size = _bufferSize;
            status = PdhGetFormattedCounterArrayW(_counter, PdhFmtDouble | PdhFmtNoCap100, ref size, out uint count, (nint)_buffer);
            if (status == PdhMoreData)
            {
                // Grown with room to spare, as programs start and their engines join the list.
                NativeMemory.Free(_buffer);
                _bufferSize = size + (size / 2);
                _buffer = (byte*)NativeMemory.Alloc(_bufferSize);
                size = _bufferSize;
                status = PdhGetFormattedCounterArrayW(_counter, PdhFmtDouble | PdhFmtNoCap100, ref size, out count, (nint)_buffer);
            }

            if (status == PdhInvalidData)
            {
                // Two readings are needed for a rate; the first query of all has only one.
                return 0;
            }

            if (status != 0)
            {
                return null;
            }

            // Kept between readings and looked up by a slice of the instance name, so only an engine type not seen
            // before costs a string. One that went quiet stays at zero, which never wins the maximum.
            foreach (string engine in _byEngine.Keys)
            {
                CollectionsMarshal.GetValueRefOrNullRef(_byEngine, engine) = 0;
            }

            Dictionary<string, double>.AlternateLookup<ReadOnlySpan<char>> lookup = _byEngine.GetAlternateLookup<ReadOnlySpan<char>>();
            var items = (CounterValueItem*)_buffer;
            bool any = false;
            for (uint i = 0; i < count; i++)
            {
                CounterValueItem item = items[i];

                // An instance that appeared since the last reading has no rate yet, as the category's reading skips it.
                if (item.Value.Status is not (PdhCstatusValidData or PdhCstatusNewData))
                {
                    continue;
                }

                // Instance names look like "pid_1234_luid_0x..._phys_0_eng_0_engtype_3D".
                ReadOnlySpan<char> name = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((char*)item.Name);
                int marker = name.LastIndexOf("engtype_", StringComparison.Ordinal);
                ReadOnlySpan<char> engine = marker >= 0 ? name[marker..] : [];
                lookup[engine] = lookup.TryGetValue(engine, out double sum) ? sum + item.Value.Double : item.Value.Double;
                any = true;
            }

            if (!any)
            {
                return 0;
            }

            double busiest = 0;
            foreach (double usage in _byEngine.Values)
            {
                busiest = Math.Max(busiest, usage);
            }

            return Math.Clamp(busiest / 100, 0, 1);
        }

        public void Dispose()
        {
            Release();
            GC.SuppressFinalize(this);
        }

        private void Release()
        {
            if (_query != 0)
            {
                PdhCloseQuery(_query);
                _query = 0;
                _counter = 0;
            }

            NativeMemory.Free(_buffer);
            _buffer = null;
            _bufferSize = 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CounterValue
        {
            public uint Status;
            public double Double;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CounterValueItem
        {
            public nint Name;
            public CounterValue Value;
        }

        [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
        private static partial uint PdhOpenQueryW(string? dataSource, nint userData, out nint query);

        [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)]
        private static partial uint PdhAddEnglishCounterW(nint query, string fullCounterPath, nint userData, out nint counter);

        [LibraryImport("pdh.dll")]
        private static partial uint PdhCollectQueryData(nint query);

        [LibraryImport("pdh.dll")]
        private static partial uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bufferSize, out uint itemCount, nint itemBuffer);

        [LibraryImport("pdh.dll")]
        private static partial uint PdhCloseQuery(nint query);
    }
}
