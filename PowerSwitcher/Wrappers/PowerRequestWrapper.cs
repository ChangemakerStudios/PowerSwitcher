using System;
using System.Runtime.InteropServices;

namespace PowerSwitcher.Wrappers
{
    /// <summary>
    /// Applies or clears a Windows power availability request so the system (and optionally the display)
    /// does not enter idle sleep.
    /// </summary>
    public interface IPowerRequestBackend : IDisposable
    {
        void Apply(bool keepSystemAwake, bool keepDisplayOn, string reason);
    }

    /// <summary>
    /// Wraps Windows' PowerCreateRequest / PowerSetRequest / PowerClearRequest APIs.
    /// Unlike SetThreadExecutionState, power requests are not thread-affine, show a human-readable
    /// reason in `powercfg /requests`, and support Modern Standby (ExecutionRequired). Windows
    /// automatically releases the request if the process exits.
    /// </summary>
    public sealed class Win32PowerRequestBackend : IPowerRequestBackend
    {
        static readonly IntPtr InvalidHandleValue = new IntPtr(-1);

        const uint POWER_REQUEST_CONTEXT_VERSION = 0;
        const uint POWER_REQUEST_CONTEXT_SIMPLE_STRING = 1;

        readonly object gate = new object();
        IntPtr handle = IntPtr.Zero;
        string currentReason;
        bool systemHeld;
        bool executionHeld;
        bool displayHeld;
        bool disposed;

        public void Apply(bool keepSystemAwake, bool keepDisplayOn, string reason)
        {
            lock (gate)
            {
                if (disposed) { return; }

                if (!keepSystemAwake)
                {
                    releaseCurrent();
                    return;
                }

                var effectiveReason = string.IsNullOrWhiteSpace(reason) ? "PowerPlanSwitcher: Keep awake" : reason;

                // If the handle doesn't exist yet or the reason text changed, create and activate the new handle
                // before releasing the old one so there is no gap where idle sleep could trigger.
                if (handle == IntPtr.Zero || !string.Equals(currentReason, effectiveReason, StringComparison.Ordinal))
                {
                    var newHandle = createRequest(effectiveReason);
                    if (newHandle == IntPtr.Zero) { return; }

                    bool newSystem = false, newExecution = false, newDisplay = false;
                    try
                    {
                        newSystem = PowerSetRequest(newHandle, PowerRequestType.PowerRequestSystemRequired);
                        // ExecutionRequired keeps work running on Modern Standby systems; some environments return ERROR_NOT_SUPPORTED.
                        newExecution = PowerSetRequest(newHandle, PowerRequestType.PowerRequestExecutionRequired);
                        if (keepDisplayOn)
                        {
                            newDisplay = PowerSetRequest(newHandle, PowerRequestType.PowerRequestDisplayRequired);
                        }
                    }
                    catch
                    {
                        clearAndClose(newHandle, newSystem, newExecution, newDisplay);
                        throw;
                    }

                    releaseCurrent();
                    handle = newHandle;
                    currentReason = effectiveReason;
                    systemHeld = newSystem;
                    executionHeld = newExecution;
                    displayHeld = newDisplay;
                    return;
                }

                // Same handle & reason: just update the display request flag if it changed.
                if (keepDisplayOn && !displayHeld)
                {
                    displayHeld = PowerSetRequest(handle, PowerRequestType.PowerRequestDisplayRequired);
                }
                else if (!keepDisplayOn && displayHeld)
                {
                    PowerClearRequest(handle, PowerRequestType.PowerRequestDisplayRequired);
                    displayHeld = false;
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) { return; }
                disposed = true;
                releaseCurrent();
            }
        }

        private void releaseCurrent()
        {
            if (handle == IntPtr.Zero) { return; }
            clearAndClose(handle, systemHeld, executionHeld, displayHeld);
            handle = IntPtr.Zero;
            currentReason = null;
            systemHeld = false;
            executionHeld = false;
            displayHeld = false;
        }

        private static void clearAndClose(IntPtr requestHandle, bool system, bool execution, bool display)
        {
            if (display) { PowerClearRequest(requestHandle, PowerRequestType.PowerRequestDisplayRequired); }
            if (execution) { PowerClearRequest(requestHandle, PowerRequestType.PowerRequestExecutionRequired); }
            if (system) { PowerClearRequest(requestHandle, PowerRequestType.PowerRequestSystemRequired); }
            CloseHandle(requestHandle);
        }

        private static IntPtr createRequest(string reason)
        {
            IntPtr reasonPtr = Marshal.StringToHGlobalUni(reason);
            try
            {
                var context = new REASON_CONTEXT
                {
                    Version = POWER_REQUEST_CONTEXT_VERSION,
                    Flags = POWER_REQUEST_CONTEXT_SIMPLE_STRING,
                    SimpleReasonString = reasonPtr,
                };

                var created = PowerCreateRequest(ref context);
                if (created == IntPtr.Zero || created == InvalidHandleValue)
                {
                    return IntPtr.Zero;
                }

                return created;
            }
            finally
            {
                Marshal.FreeHGlobal(reasonPtr);
            }
        }

        #region DLL imports

        private enum PowerRequestType
        {
            PowerRequestDisplayRequired = 0,
            PowerRequestSystemRequired = 1,
            PowerRequestAwayModeRequired = 2,
            PowerRequestExecutionRequired = 3,
        }

        // Matches native REASON_CONTEXT size across x64/ARM64/x86 when Flags == POWER_REQUEST_CONTEXT_SIMPLE_STRING.
        [StructLayout(LayoutKind.Sequential)]
        private struct REASON_CONTEXT
        {
            public uint Version;
            public uint Flags;
            public IntPtr SimpleReasonString;
            public ulong DetailedPadding1;
            public IntPtr DetailedPadding2;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr PowerCreateRequest(ref REASON_CONTEXT context);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerSetRequest(IntPtr powerRequest, PowerRequestType requestType);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool PowerClearRequest(IntPtr powerRequest, PowerRequestType requestType);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr hObject);

        #endregion
    }
}
