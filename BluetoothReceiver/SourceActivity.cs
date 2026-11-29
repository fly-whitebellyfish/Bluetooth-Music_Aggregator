namespace BluetoothReceiver;

public sealed class SourceActivity
{
    private const int SignalHoldMilliseconds = 3500;
    private const string Waiting = "蓝牙已连接 · 等待设备播放";
    private const string RouteHint = "播放中无声？请在「媒体输出」选回电脑，或选中设备后点击「恢复此设备音频」";
    private long? lastSignal;
    private string? sessionKey;
    public string Status { get; private set; } = Waiting;

    public void Reset()
    {
        sessionKey = null;
        lastSignal = null;
        Status = Waiting;
    }

    public string ReadFailed()
    {
        Reset();
        return Status = "蓝牙已连接 · 无法读取设备电平";
    }

    public string Observe(SourceVolume? sample, long now)
    {
        if (sample == null)
        {
            Reset();
            return Status = "蓝牙已连接 · 未识别到独立音频会话\n" + RouteHint;
        }
        if (sessionKey != sample.SessionKey || !sample.Active || sample.Muted || sample.Volume == 0)
            lastSignal = null;
        sessionKey = sample.SessionKey;
        if (sample.Muted || sample.Volume == 0)
            return Status = "蓝牙已连接 · 此设备在电脑端已静音";
        if (sample.Active && sample.Peak > 0.0001f)
            lastSignal = now;
        return Status = lastSignal is long last && now - last < SignalHoldMilliseconds
            ? "蓝牙已连接 · 正在接收音频"
            : "蓝牙已连接 · 暂未检测到声音\n" + RouteHint;
    }
}
