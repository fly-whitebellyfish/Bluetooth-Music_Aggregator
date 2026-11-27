using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace BluetoothReceiver;

public sealed class SingleInstance : IDisposable
{
    private readonly Mutex mutex;
    private readonly EventWaitHandle activation;
    private RegisteredWaitHandle? listener;
    public bool IsFirst { get; }
    public SingleInstance(string name = "BluetoothReceiver.Desktop.V1")
    {
        // Create the signal before the mutex so a concurrent launch can always signal the winner.
        activation = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + name + ".Activate");
        mutex = new Mutex(false, "Local\\" + name, out bool first);
        IsFirst = first;
    }
    public void Listen(Action activate)
    {
        if (!IsFirst) throw new InvalidOperationException("仅主实例可监听激活请求。");
        listener = ThreadPool.RegisterWaitForSingleObject(activation, (_, _) => activate(), null, Timeout.Infinite, false);
    }
    public void ActivateExisting()
    {
        using var self = Process.GetCurrentProcess();
        foreach (var process in Process.GetProcessesByName(self.ProcessName))
        {
            using (process)
            {
                try { if (process.Id != self.Id && process.SessionId == self.SessionId) AllowSetForegroundWindow((uint)process.Id); }
                catch (InvalidOperationException) { }
            }
        }
        activation.Set();
    }
    public void Dispose() { listener?.Unregister(null); activation.Dispose(); mutex.Dispose(); }
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint processId);
}
