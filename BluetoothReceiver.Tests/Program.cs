using BluetoothReceiver;
int passed=0;
async Task Test(string name,Func<Task> body){await body();Console.WriteLine("PASS "+name);passed++;}
void Check(bool ok,string why){if(!ok)throw new Exception(why);}
await Test("三角色锁定并纠正其他耳机抢占",()=>{
 using var f=new Fixture();f.C.Configure("a",true);Check(f.C.LockVerified,"未锁定");f.Audio.Defaults[1]="b";f.C.Refresh();Check(f.Audio.Defaults.All(x=>x=="a"),"未纠正");return Task.CompletedTask;
});
await Test("不启用锁定时选择输出也立即切换",()=>{
 using var f=new Fixture();f.C.Configure(null,false);f.C.SetTarget("a");Check(f.C.ActualId=="a"&&!f.C.LockEnabled,"选择未生效");return Task.CompletedTask;
});
await Test("两台同时连接拥有不同接收器且保持连接",async()=>{
 using var f=new Fixture();await f.C.ConnectAllAsync(["one","two"]);Check(f.C.ConnectedCount==2&&f.Receivers.Count==2,"未支持多连接");Check(f.Receivers.All(r=>!r.Disposed),"第二台关闭了第一台");
});
await Test("全部连接不重复已连接设备",async()=>{
 using var f=new Fixture();await f.C.ConnectAsync("one");await f.C.ConnectAllAsync(["one","two","two"]);Check(f.Receivers.Count==2&&f.C.ConnectedCount==2,"重复连接");
});
await Test("断开一台不影响另一台",async()=>{
 using var f=new Fixture();await f.C.ConnectAllAsync(["one","two"]);f.C.StopDevice("one");Check(f.C.Device("two").Connected&&!f.Receivers[1].Disposed&&f.Receivers[0].Disposed,"错误释放其他连接");
});
await Test("一台连接失败另一台仍可播放",async()=>{
 using var f=new Fixture();f.Next=()=>new FakeReceiver{Fail=true};await f.C.ConnectAsync("bad");f.Next=()=>new FakeReceiver();await f.C.ConnectAsync("good");Check(f.C.ConnectedCount==1&&f.C.Device("bad").Status.Contains("模拟离线"),"失败相互影响");
});
await Test("重复点击同一台仅建立一次连接",async()=>{
 using var f=new Fixture();var gate=new TaskCompletionSource();f.Next=()=>new FakeReceiver{Gate=gate};var first=f.C.ConnectAsync("one");await f.C.ConnectAsync("one");Check(f.Receivers.Count==1,"重复连接");gate.SetResult();await first;Check(f.C.Connected,"未完成");
});
await Test("连接中仍可连接第二台",async()=>{
 using var f=new Fixture();var gate=new TaskCompletionSource();f.Next=()=>new FakeReceiver{Gate=gate};var first=f.C.ConnectAsync("one");f.Next=()=>new FakeReceiver();await f.C.ConnectAsync("two");Check(f.C.Device("two").Connected&&f.C.Device("one").Busy,"全局忙碌阻塞第二台");gate.SetResult();await first;
});
await Test("锁定耳机丢失停止所有连接且恢复后不自动重连",async()=>{
 using var f=new Fixture();f.C.Configure("a",true);await f.C.ConnectAllAsync(["one","two"]);f.Audio.Devices.RemoveAt(0);f.C.Refresh();Check(!f.C.Connected&&f.Receivers.All(r=>r.Disposed),"未停止全部");f.Audio.Devices.Add(new("a","同名耳机"));f.C.Refresh();Check(f.C.LockVerified&&!f.C.Connected&&f.Receivers.Count==2,"错误自动重连");
});
await Test("输出丢失不会被迟到连接结果覆盖",async()=>{
 using var f=new Fixture();f.C.Configure("a",true);var gate=new TaskCompletionSource();f.Next=()=>new FakeReceiver{Gate=gate};var task=f.C.ConnectAsync("one");f.Audio.Devices.RemoveAt(0);f.C.Refresh();gate.SetResult();await task;Check(!f.C.Connected&&!f.C.Busy,"迟到结果破坏状态");
});
await Test("取消后重连同一设备，旧回调不会断开新连接",async()=>{
 using var f=new Fixture();var gate=new TaskCompletionSource();f.Next=()=>new FakeReceiver{Gate=gate};var old=f.C.ConnectAsync("one");var oldReceiver=f.Receivers[0];f.C.StopDevice("one");f.Next=()=>new FakeReceiver();await f.C.ConnectAsync("one");oldReceiver.Emit(false);gate.SetResult();await old;Check(f.C.Device("one").Connected&&!f.Receivers[1].Disposed,"旧事件影响新连接");
});
await Test("远端断开仅影响对应设备",async()=>{
 using var f=new Fixture();await f.C.ConnectAllAsync(["one","two"]);f.Receivers[0].Emit(false);Check(!f.C.Device("one").Connected&&f.C.Device("two").Connected,"远端断开影响其他设备");
});
await Test("目标缺失禁止全部连接",async()=>{
 using var f=new Fixture();f.C.Configure("missing",true);await f.C.ConnectAllAsync(["one","two"]);Check(f.Receivers.Count==0,"缺少目标仍连接");
});
await Test("切换失败停止所有连接且不假报锁定",async()=>{
 using var f=new Fixture();f.C.Configure("a",true);await f.C.ConnectAllAsync(["one","two"]);f.Audio.Fail=true;f.C.Refresh();Check(!f.C.Connected&&!f.C.LockVerified&&f.C.OutputStatus.Contains("模拟失败"),"失败未阻止接收");
});
await Test("同名设备按 ID 选择，失败不覆盖旧目标",()=>{
 using var f=new Fixture();f.C.Configure("a",true);f.C.SetTarget("b");f.C.SetTarget("missing");Check(f.C.TargetId=="b"&&!f.C.LockVerified,"同名混淆或覆盖");return Task.CompletedTask;
});
await Test("关闭锁定后尊重系统改变",()=>{
 using var f=new Fixture();f.C.Configure("a",true);f.C.EnableLock(false);f.Audio.Defaults=["b","b","b"];int count=f.Audio.Sets;f.C.Refresh();Check(f.C.ActualId=="b"&&count==f.Audio.Sets,"解锁仍切换");return Task.CompletedTask;
});
await Test("系统没有保持输出时不显示成功",()=>{
 using var f=new Fixture();f.Audio.Ignore=true;f.C.Configure("a",true);Check(!f.C.LockVerified,"错误显示成功");return Task.CompletedTask;
});
await Test("无可用输出禁止连接",async()=>{
 using var f=new Fixture();f.Audio.Defaults=[null,null,null];await f.C.ConnectAsync("one");Check(f.Receivers.Count==0,"无输出允许连接");
});
await Test("全部断开释放所有接收对象",async()=>{
 using var f=new Fixture();await f.C.ConnectAllAsync(["one","two"]);f.C.Stop();Check(f.Receivers.All(r=>r.Disposed)&&!f.C.Connected,"资源未释放");
});
await Test("退出释放多连接和监听且可重复调用",async()=>{
 var f=new Fixture();await f.C.ConnectAllAsync(["one","two"]);f.C.Dispose();f.C.Dispose();Check(f.Audio.Disposed&&f.Receivers.All(r=>r.Disposed),"退出未释放");
});
await Test("独立音量仅匹配完整蓝牙源名称",()=>{
 Check(DeviceVolume.Matches("麦克风 (我的手机 A2DP SNK)","我的手机",["我的手机","平板"]),"未匹配蓝牙源");
 Check(!DeviceVolume.Matches("播放器 我的手机","我的手机",["我的手机"]),"误匹配普通应用");
 Check(!DeviceVolume.Matches("麦克风 (我的手机 Pro A2DP SNK)","我的手机",["我的手机","我的手机 Pro"]),"误匹配相似设备");
 return Task.CompletedTask;
});
await Test("同名设备不能安全区分时禁止音量映射",()=>{
 Check(!DeviceVolume.Matches("麦克风 (手机 A2DP SNK)","手机",["手机","手机"]),"同名设备误控");
 Check(!DeviceVolume.Matches("A2DP SNK","",[""]),"空名称误控");return Task.CompletedTask;
});
await Test("重复启动信号可唤醒已有实例",async()=>{
 string name="BluetoothReceiver.Test."+Guid.NewGuid();using var first=new SingleInstance(name);
 Check(first.IsFirst,"主实例判断错误");var received=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
 first.Listen(()=>received.TrySetResult());using var second=new SingleInstance(name);Check(!second.IsFirst,"第二实例未识别");
 second.ActivateExisting();await received.Task.WaitAsync(TimeSpan.FromSeconds(3));
});
await Test("窗口未就绪时的启动信号不会丢失",async()=>{
 string name="BluetoothReceiver.Test."+Guid.NewGuid();using var first=new SingleInstance(name);using var second=new SingleInstance(name);
 second.ActivateExisting();var received=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
 first.Listen(()=>received.TrySetResult());await received.Task.WaitAsync(TimeSpan.FromSeconds(3));
});
SourceVolume playing = new(1, false, .04f, true, "输出", "会话一");
var quiet = playing with { Peak = 0 };
await Test("手机保留连接但转走声音，短暂停顿后恢复或转为无声", () => {
 var activity = new SourceActivity();
 Check(activity.Observe(playing, 1000).Contains("正在接收"), "漏报播放");
 Check(activity.Observe(quiet, 2000).Contains("正在接收"), "短暂静音闪烁");
 Check(activity.Observe(quiet, 5000).Contains("媒体输出"), "持续静音缺少切回提示");
 Check(activity.Observe(playing, 6000).Contains("正在接收"), "切回后未恢复");
 return Task.CompletedTask;
});
await Test("会话消失、替换或读取失败清除原电平", () => {
 var activity = new SourceActivity();
 activity.Observe(playing, 0);
 Check(activity.Observe(null, 100).Contains("未识别"), "会话消失仍报正在接收");
 activity.Observe(playing, 200);
 Check(activity.Observe(quiet with { SessionKey = "新会话" }, 300).Contains("暂未"), "新会话继承旧电平");
 activity.Observe(playing, 400);
 Check(activity.ReadFailed().Contains("无法读取") && activity.Observe(quiet, 500).Contains("暂未"), "读取失败后残留电平");
 activity.Reset();
 Check(activity.Status.Contains("等待"), "重新连接未重置");
 return Task.CompletedTask;
});
await Test("每台设备独立判断，静音与非活动会话不误报播放", () => {
 var phone = new SourceActivity();
 var tablet = new SourceActivity();
 phone.Observe(playing, 0);
 Check(tablet.Observe(quiet, 0).Contains("暂未") && phone.Status.Contains("正在接收"), "两台设备状态串用");
 Check(phone.Observe(playing with { Active = false }, 100).Contains("暂未"), "非活动会话保留电平");
 Check(phone.Observe(playing with { Muted = true }, 200).Contains("静音"), "静音误判");
 Check(phone.Observe(playing with { Volume = 0 }, 300).Contains("静音"), "零音量误判");
 Check(!DeviceVolume.Matches("A2DP SNK", "手机", ["手机"]), "误取其他音频源");
 Check(!DeviceVolume.Matches("Phone A2DP SNK", "phone", ["phone", "Phone"]), "忽略大小写的重名被错误识别");
 return Task.CompletedTask;
});
await Test("恢复音频仅重建当前设备，忽略重复点击和旧回调", async () => {
 using var f = new Fixture();
 await f.C.ConnectAllAsync(["phone", "tablet"]);
 var old = f.Receivers[0];
 var recovery = f.C.RecoverAsync("phone");
 Check(old.Disposed && f.C.Device("phone").Busy, "未释放旧会话");
 await f.C.RecoverAsync("phone");
 await f.C.ConnectAsync("phone");
 old.Emit(false);
 await recovery;
 Check(f.Receivers.Count == 3 && f.C.ConnectedCount == 2 && !f.Receivers[1].Disposed, "恢复影响其他设备或重复建连");
});
await Test("恢复等待期间取消，不会稍后又连上手机", async () => {
 using var f = new Fixture();
 await f.C.ConnectAsync("phone");
 var recovery = f.C.RecoverAsync("phone");
 f.C.StopDevice("phone");
 await recovery;
 Check(!f.C.Connected && !f.C.Busy && f.Receivers.Count == 1, "取消后仍尝试建连");
});
await Test("恢复期间锁定目标消失，停止恢复", async () => {
 using var f = new Fixture();
 f.C.Configure("a", true);
 await f.C.ConnectAsync("phone");
 var recovery = f.C.RecoverAsync("phone");
 f.Audio.Devices.RemoveAt(0);
 await recovery;
 Check(!f.C.Connected && !f.C.Busy && f.Receivers.Count == 1 && !f.C.LockVerified, "目标消失仍恢复接收");
});
Console.WriteLine($"{passed} tests passed.");
sealed class Fixture:IDisposable
{
 public FakeAudio Audio=new();public List<FakeReceiver> Receivers=new();public Func<FakeReceiver> Next=()=>new();public Controller C;
 public Fixture(){C=new Controller(Audio,()=>{var r=Next();Receivers.Add(r);return r;});C.Configure(null,false);}
 public void Dispose()=>C.Dispose();
}
sealed class FakeAudio:IAudioOutput
{
 public List<OutputDevice> Devices=[new("a","同名耳机"),new("b","同名耳机")];public string?[] Defaults=["b","b","b"];
 public bool Fail,Ignore,Disposed;public int Sets;public event Action? Changed {add{} remove{}}
 public IReadOnlyList<OutputDevice> List()=>Devices.ToArray();public string? Default(int role)=>Defaults[role];
 public void SetDefault(string id){Sets++;if(Fail)throw new Exception("模拟失败");if(!Ignore)Defaults=[id,id,id];}public void Dispose()=>Disposed=true;
}
sealed class FakeReceiver:IReceiver
{
 public TaskCompletionSource? Gate;public bool Fail,Disposed;public bool IsOpen {get;private set;} public event Action<bool>? StateChanged;
 public async Task OpenAsync(string id,CancellationToken cancellation){if(Fail)throw new Exception("模拟离线");if(Gate!=null)await Gate.Task;IsOpen=true;}
 public void Emit(bool value){IsOpen=value;StateChanged?.Invoke(value);}public void Close(){Disposed=true;IsOpen=false;}public void Dispose()=>Close();
}
