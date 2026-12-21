using System;
using System.Runtime.InteropServices;

namespace Holos.Foundation.Worker;

/// <summary>Coalesces concurrent signals. Only the owner calls Complete, including after failure.</summary>
public sealed class ScanGate
{
    private int _state;
    private readonly object _sync = new();
    public bool Native { get; }

    public ScanGate(bool preferNative)
    {
        if (!preferNative) return;
        try
        {
            int probe = 0;
            Native = Transition(ref probe, 0) == 1 && Transition(ref probe, 1) == 0 && probe == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Native = false;
        }
    }

    [DllImport("holos_worker", EntryPoint = "holos_scan_v1", CallingConvention = CallingConvention.Cdecl)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    private static extern int Transition(ref int state, int complete);

    public bool Request()
    {
        if (Native) return Transition(ref _state, 0) != 0;
        lock (_sync)
        {
            bool owner = _state == 0;
            _state = owner ? 1 : 2;
            return owner;
        }
    }

    public bool Complete()
    {
        if (Native) return Transition(ref _state, 1) != 0;
        lock (_sync)
        {
            if (_state == 0) return false;
            return --_state == 1;
        }
    }
}
