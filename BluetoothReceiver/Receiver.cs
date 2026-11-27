using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Media.Audio;

namespace BluetoothReceiver;
public interface IReceiver : IDisposable
{
    event Action<bool>? StateChanged;
    bool IsOpen { get; }
    Task OpenAsync(string id, CancellationToken cancellation);
    void Close();
}

public sealed class Receiver : IReceiver
{
    private sealed class Session(AudioPlaybackConnection connection, string id, CancellationToken token)
    {
        public readonly AudioPlaybackConnection Connection = connection;
        public readonly string Id = id;
        public readonly CancellationTokenSource Cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        public bool Opening = true;
        public bool LastOpen;
        public Timer? Monitor;
    }
    private readonly object gate = new();
    private Session? session;
    public event Action<bool>? StateChanged;
    public bool IsOpen
    {
        get
        {
            lock(gate)
            {
                if(session == null)return false;
                try { return session.Connection.State == AudioPlaybackConnectionState.Opened; }
                catch(Exception ex) { Storage.Log("读取蓝牙状态失败："+ex.Message);return false; }
            }
        }
    }
    public async Task OpenAsync(string id, CancellationToken cancellation)
    {
        Close();
        Session current;
        lock(gate)
        {
            var connection=AudioPlaybackConnection.TryCreateFromId(id)
                ?? throw new InvalidOperationException("无法创建音频连接，请检查设备配对和媒体音频。");
            current=new Session(connection,id,cancellation);
            session=current;
        }
        try
        {
            var token=current.Cancellation.Token;
            await current.Connection.StartAsync().AsTask(token);
            token.ThrowIfCancellationRequested();
            var result=await current.Connection.OpenAsync().AsTask(token);
            token.ThrowIfCancellationRequested();
            Storage.Log($"OpenAsync {id}: {result.Status}, error={result.ExtendedError}");
            if(result.Status!=AudioPlaybackConnectionOpenResultStatus.Success)
                throw new InvalidOperationException($"连接未成功（{result.Status}），请检查手机媒体音频。");
            for(int attempt=0;attempt<20 && current.Connection.State!=AudioPlaybackConnectionState.Opened;attempt++)
                await Task.Delay(100,token);
            token.ThrowIfCancellationRequested();
            if(current.Connection.State!=AudioPlaybackConnectionState.Opened)
                throw new InvalidOperationException("设备在建立连接时已断开，请重新连接。");
            current.LastOpen=true;
        }
        catch
        {
            lock(gate) { if(ReferenceEquals(session,current))session=null; }
            throw;
        }
        finally
        {
            lock(gate)
            {
                current.Opening=false;
                if(ReferenceEquals(session,current))
                    current.Monitor=new Timer(_=>Poll(current),null,500,500);
                else Release(current);
            }
        }
    }
    // Do not subscribe to WinRT StateChanged: the event sender's DeviceId caused a native
    // access violation on this machine. Read only the owned connection, serialized with disposal.
    private void Poll(Session current)
    {
        bool opened;
        lock(gate)
        {
            if(!ReferenceEquals(session,current))return;
            try { opened=current.Connection.State==AudioPlaybackConnectionState.Opened; }
            catch(Exception ex) { Storage.Log("读取蓝牙状态失败："+ex.Message);opened=false; }
            if(opened==current.LastOpen)return;
            current.LastOpen=opened;
        }
        Storage.Log($"蓝牙状态 {current.Id}: {(opened ? "Opened" : "Closed")}");
        try { StateChanged?.Invoke(opened); }
        catch(Exception ex) { Storage.Log("分发蓝牙状态失败："+ex.Message); }
    }
    public void Close()
    {
        lock(gate)
        {
            var previous=session;
            session=null;
            if(previous==null)return;
            previous.Monitor?.Dispose();
            // Cancellation requests cancellation of the WinRT operation; never Dispose from
            // a cancellation callback while another thread is reading the native object.
            previous.Cancellation.Cancel();
            if(!previous.Opening)Release(previous);
        }
    }
    private static void Release(Session current)
    {
        current.Monitor?.Dispose();
        try { current.Connection.Dispose(); }
        catch(Exception ex) { Storage.Log("释放蓝牙连接失败："+ex.Message); }
        finally { current.Cancellation.Dispose(); }
    }
    public void Dispose()=>Close();
}
