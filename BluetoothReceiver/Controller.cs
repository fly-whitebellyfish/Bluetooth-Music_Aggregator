using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BluetoothReceiver;

public sealed class DeviceConnection(string id)
{
    public string Id { get; } = id;
    public bool Busy { get; internal set; }
    public bool Connected { get; internal set; }
    public string Status { get; internal set; } = "未连接";
    internal IReceiver? Receiver;
    internal CancellationTokenSource? Pending;
    internal long Generation;
}

// State changes run on the UI dispatcher. Each device owns its receiver and cancellation.
public sealed class Controller : IDisposable
{
    private readonly IAudioOutput audio;
    private readonly Func<IReceiver> createReceiver;
    private readonly Action<Action> dispatch;
    private readonly Dictionary<string, DeviceConnection> devices = new();
    private bool disposed;
    private string notice = "等待设备连接";
    public Controller(IAudioOutput audio, Func<IReceiver> createReceiver, Action<Action>? dispatch = null)
    { this.audio = audio; this.createReceiver = createReceiver; this.dispatch = dispatch ?? (action => action()); }
    public event Action? Changed;
    public IReadOnlyList<OutputDevice> Outputs { get; private set; } = Array.Empty<OutputDevice>();
    public IReadOnlyCollection<DeviceConnection> Connections => devices.Values;
    public DeviceConnection Device(string id)
    {
        if (!devices.TryGetValue(id, out var item)) devices[id] = item = new DeviceConnection(id);
        return item;
    }
    public string? ActualId { get; private set; }
    public string? TargetId { get; private set; }
    public bool LockEnabled { get; private set; }
    public bool LockVerified { get; private set; }
    public bool Busy => devices.Values.Any(d => d.Busy);
    public bool Connected => devices.Values.Any(d => d.Connected);
    public int ConnectedCount => devices.Values.Count(d => d.Connected);
    public string Status => Connected ? $"已连接 {ConnectedCount} 台设备" + (Busy ? " · 正在连接其他设备…" : "") : Busy ? "正在建立音频连接…" : notice;
    public string OutputStatus { get; private set; } = "跟随 Windows 默认输出";
    public void Configure(string? target, bool enabled) { TargetId = target; LockEnabled = enabled; Refresh(); }
    public void SetTarget(string id)
    {
        try
        {
            if (!audio.List().Any(d => d.Id == id)) throw new InvalidOperationException("所选播放设备已不可用。");
            audio.SetDefault(id);
            TargetId = id;
            Refresh();
        }
        catch (Exception ex)
        {
            LockVerified = false;
            if (LockEnabled) Stop("输出切换失败，已停止全部接收");
            OutputStatus = "切换失败：" + ex.Message;
            Changed?.Invoke();
        }
    }
    public void EnableLock(bool enabled) { LockEnabled = enabled; Refresh(); }
    public void Refresh()
    {
        if (disposed) return;
        try
        {
            Outputs = audio.List(); ActualId = audio.Default(1); LockVerified = false;
            if (!LockEnabled) OutputStatus = "未锁定 · 选择设备会立即切换输出";
            else if (TargetId == null || !Outputs.Any(d => d.Id == TargetId))
            {
                Stop("指定播放设备不可用，已停止全部接收");
                OutputStatus = "等待指定设备恢复 · 恢复后需手动连接";
            }
            else
            {
                audio.SetDefault(TargetId);
                LockVerified = Enumerable.Range(0, 3).All(role => audio.Default(role) == TargetId);
                if (!LockVerified) throw new InvalidOperationException("系统默认输出验证失败。");
                ActualId = audio.Default(1);
                OutputStatus = "已锁定 · 默认播放与默认通信输出";
            }
            if (ActualId == null && (Busy || Connected)) Stop("没有可用的默认输出，已停止全部接收");
        }
        catch (Exception ex)
        {
            LockVerified = false; ActualId = null;
            Stop("无法读取或维持播放输出，已停止全部接收");
            OutputStatus = "音频设备异常：" + ex.Message;
        }
        Changed?.Invoke();
    }
    public Task ConnectAsync(string id) => OpenDeviceAsync(id, recover: false);
    public Task RecoverAsync(string id) => OpenDeviceAsync(id, recover: true);

    private async Task OpenDeviceAsync(string id, bool recover)
    {
        var item = Device(id);
        if (disposed || item.Busy || item.Connected != recover) return;
        Refresh();
        if ((LockEnabled && !LockVerified) || ActualId == null)
        {
            item.Status = notice = "请先恢复可用的播放输出"; Changed?.Invoke(); return;
        }
        if (recover && !item.Connected) return;
        long request = ++item.Generation;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        item.Pending = cancellation;
        item.Busy = true;
        item.Status = recover ? "正在恢复此设备音频…" : "正在连接…";
        IReceiver? current = null;
        try
        {
            if (recover)
            {
                item.Connected = false;
                Release(item);
                Changed?.Invoke();
                // Give the Bluetooth stack time to release the old media transport.
                await Task.Delay(1250, cancellation.Token);
                Refresh();
                if (request != item.Generation || disposed) return;
            }
            current = createReceiver(); item.Receiver = current;
            current.StateChanged += opened => dispatch(() =>
            {
                if (disposed || request != item.Generation || !ReferenceEquals(item.Receiver, current)) return;
                if (!opened && !current.IsOpen && item.Connected) StopDevice(id, "设备已断开，请重新连接");
            });
            Changed?.Invoke();
            await current.OpenAsync(id, cancellation.Token);
            if (request != item.Generation || disposed) return;
            Refresh();
            if (request != item.Generation) return;
            item.Connected = true; item.Status = "蓝牙已连接";
        }
        catch (Exception ex)
        {
            if (request == item.Generation)
            {
                Release(item);
                item.Status = ex is OperationCanceledException ? "连接超时，请确认手机在线" : "连接失败：" + ex.Message;
                notice = item.Status;
            }
        }
        finally
        {
            if (request == item.Generation) { item.Busy = false; item.Pending = null; Changed?.Invoke(); }
        }
    }
    public Task ConnectAllAsync(IEnumerable<string> ids) => Task.WhenAll(ids.Distinct().Select(ConnectAsync));
    public void StopDevice(string id, string message = "已断开")
    {
        if (!devices.TryGetValue(id, out var item)) return;
        item.Generation++; item.Pending?.Cancel(); item.Pending = null;
        Release(item); item.Busy = false; item.Connected = false; item.Status = message;
        notice = message; Changed?.Invoke();
    }
    private static void Release(DeviceConnection item)
    {
        var receiver = item.Receiver; item.Receiver = null;
        try { receiver?.Dispose(); } catch (Exception ex) { Storage.Log("释放连接：" + ex.Message); }
    }
    public void Stop(string message = "已断开全部设备")
    {
        foreach (var id in devices.Keys.ToArray()) StopDevice(id, message);
        notice = message; Changed?.Invoke();
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; Stop(); audio.Dispose();
    }
}
