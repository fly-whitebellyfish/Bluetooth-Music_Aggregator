using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;
using Forms = System.Windows.Forms;

namespace BluetoothReceiver;

public sealed class PhoneDevice(string id, string name) : INotifyPropertyChanged
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    internal SourceActivity Activity { get; } = new();
    private string status = "未连接";
    private double volume=100;
    private bool available,muted;
    private string volumeHint="播放后显示独立音量";
    private double peak;
    public string Status { get => status; set {status=value;Notify(nameof(Status));} }
    public double Volume {get=>volume;set{volume=value;Notify(nameof(Volume));Notify(nameof(VolumeLabel));}}
    public string VolumeLabel=>$"{Volume:0}%";
    public bool VolumeAvailable {get=>available;set{available=value;Notify(nameof(VolumeAvailable));}}
    public bool Muted {get=>muted;set{muted=value;Notify(nameof(Muted));}}
    public string VolumeHint {get=>volumeHint;set{volumeHint=value;Notify(nameof(VolumeHint));}}
    public double Peak {get=>peak;set{peak=value;Notify(nameof(Peak));}}
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify(string name)=>PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(name));
}
public partial class MainWindow : Window
{
    private readonly Preferences preferences;
    private readonly Controller controller;
    private readonly IAudioOutput audio;
    private readonly AudioHealth health = new();
    private readonly DeviceVolume sourceVolumes = new();
    private readonly System.Collections.Generic.Dictionary<string,string> appliedVolumeSessions = new();
    private bool syncingVolumes;
    private int volumeTick;
    private readonly DispatcherTimer meterTimer;
    private DateTime lastSignal = DateTime.MinValue;
    private readonly ObservableCollection<PhoneDevice> phones = new();
    private DeviceWatcher? watcher;
    private Forms.NotifyIcon? tray;
    private Icon? trayIcon;
    private readonly DispatcherTimer timer;
    private readonly bool smoke;
    private bool rendering;
    private bool exiting;
    private bool audioUpdateQueued;
    private string lastLog = "";
    public MainWindow(bool smoke = false)
    {
        this.smoke = smoke;
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 20);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 20);
        preferences = smoke ? new Preferences() : Storage.Load();
        preferences.DeviceVolumes ??= new();
        audio = new AudioDevices();
        controller = new Controller(audio, () => new Receiver(), Dispatch);
        PhoneList.ItemsSource = phones;
        controller.Changed += Render;
        audio.Changed += OnAudioChanged;
        controller.Configure(preferences.OutputId, preferences.LockOutput);
        if (controller.TargetId == null && controller.ActualId != null) controller.Configure(controller.ActualId, false);
        timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => controller.Refresh();
        timer.Start();
        meterTimer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(200) };
        meterTimer.Tick += (_,_) => { UpdateMeter(); if (++volumeTick % 5 == 0) UpdateSourceVolumes(); };
        meterTimer.Start();
        CreateTray();
        StartWatcher();
        Closing += WindowClosing;
        Loaded += (_, _) => Render();
    }
    private void Dispatch(Action action)
    {
        if (exiting || Dispatcher.HasShutdownStarted) return;
        Dispatcher.BeginInvoke(() => { if (!exiting) action(); });
    }
    private void OnAudioChanged()
    {
        Dispatch(() =>
        {
            if (audioUpdateQueued) return;
            audioUpdateQueued = true;
            Dispatcher.BeginInvoke(() => { audioUpdateQueued = false; if (!exiting) controller.Refresh(); }, DispatcherPriority.Background);
        });
    }
    private void StartWatcher()
    {
        StopWatcher();
        phones.Clear();
        DeviceWatcher current;
        try { current = DeviceInformation.CreateWatcher(AudioPlaybackConnection.GetDeviceSelector()); }
        catch (Exception ex)
        {
            EmptyPhones.Text = "无法读取蓝牙设备。请检查这台电脑的蓝牙适配器，再点击刷新。";
            Storage.Log("创建蓝牙设备监听失败：" + ex.Message);
            Render();
            return;
        }
        watcher = current;
        current.Added += (sender, info) => Dispatch(() =>
        {
            if (!ReferenceEquals(watcher, sender)) return;
            phones.Add(new PhoneDevice(info.Id, info.Name));
            RestorePhoneSelection();
            Render();
        });
        current.Removed += (sender, info) => Dispatch(() =>
        {
            if (!ReferenceEquals(watcher, sender)) return;
            var item = phones.FirstOrDefault(d => d.Id == info.Id);
            if (item == null) return;
            controller.StopDevice(info.Id, "音频源已移除");
            phones.Remove(item);
            Render();
        });
        current.Updated += (sender, update) => Dispatch(async () =>
        {
            try
            {
                var info = await DeviceInformation.CreateFromIdAsync(update.Id);
                if (!ReferenceEquals(watcher, sender) || exiting) return;
                var old = phones.FirstOrDefault(d => d.Id == info.Id);
                if (old != null && old.Name != info.Name)
                {
                    bool selected = (PhoneList.SelectedItem as PhoneDevice)?.Id == old.Id;
                    phones[phones.IndexOf(old)] = new PhoneDevice(info.Id, info.Name);
                    if (selected) RestorePhoneSelection();
                }
            }
            catch (Exception ex) { Storage.Log("更新蓝牙设备：" + ex.Message); }
        });
        current.EnumerationCompleted += (sender, _) => Dispatch(() =>
        {
            if (!ReferenceEquals(watcher, sender)) return;
            EmptyPhones.Text = "没有找到可接收音频的设备。\n请先在 Windows 设置中配对手机，并打开手机蓝牙。";
            Render();
        });
        current.Stopped += (sender, _) => Dispatch(() =>
        {
            if (!ReferenceEquals(watcher, sender)) return;
            if (sender.Status == DeviceWatcherStatus.Aborted)
            {
                controller.Stop("蓝牙设备监听已停止，请检查蓝牙并刷新");
                phones.Clear();
                EmptyPhones.Text = "无法监听蓝牙设备，请检查蓝牙并点击刷新。";
                Render();
            }
        });
        try { current.Start(); }
        catch (Exception ex) { EmptyPhones.Text = "无法读取蓝牙设备：" + ex.Message; Storage.Log(ex.ToString()); }
    }
    private void StopWatcher()
    {
        var old = watcher;
        watcher = null;
        if (old?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) old.Stop();
    }
    private void RestorePhoneSelection()
    {
        if (PhoneList.SelectedItem == null)
            PhoneList.SelectedItem = phones.FirstOrDefault(d => d.Id == preferences.PhoneId);
    }
    private void Render()
    {
        if (exiting) return;
        rendering = true;
        try
        {
            ConnectionStatus.Text = controller.Status;
            SourceCount.Text = $"{phones.Count} 台";
            foreach (var phone in phones)
            {
                var connection = controller.Device(phone.Id);
                if (!connection.Connected)
                {
                    phone.Activity.Reset();
                    appliedVolumeSessions.Remove(phone.Id);
                }
                phone.Status = connection.Connected ? phone.Activity.Status : connection.Status;
            }
            StatusDot.Fill = new SolidColorBrush(controller.Connected ? System.Windows.Media.Color.FromRgb(43,173,132) : controller.Busy ? System.Windows.Media.Color.FromRgb(230,170,60) : System.Windows.Media.Color.FromRgb(135,147,181));
            var previousItems = OutputList.ItemsSource as System.Collections.Generic.IReadOnlyList<OutputDevice>;
            if (previousItems == null || !previousItems.SequenceEqual(controller.Outputs)) OutputList.ItemsSource = controller.Outputs;
            OutputList.SelectedItem = controller.Outputs.FirstOrDefault(d => d.Id == controller.TargetId);
            LockCheck.IsChecked = controller.LockEnabled;
            OutputStatus.Text = controller.OutputStatus;
            ActualOutput.Text = controller.Outputs.FirstOrDefault(d => d.Id == controller.ActualId)?.Name ?? "无可用输出／读取失败";
            TargetOutput.Text = controller.Outputs.FirstOrDefault(d => d.Id == controller.TargetId)?.Name ?? (controller.TargetId == null ? "尚未选择" : (preferences.OutputName ?? "指定设备") + "（不可用）");
            TargetOutput.Visibility = controller.LockEnabled && controller.ActualId != controller.TargetId ? Visibility.Visible : Visibility.Collapsed;
            var selected = PhoneList.SelectedItem is PhoneDevice phoneItem ? controller.Device(phoneItem.Id) : null;
            bool outputReady = controller.ActualId != null && (!controller.LockEnabled || controller.LockVerified);
            ConnectButton.Content = selected?.Connected == true ? "恢复此设备音频" : "连接选中设备";
            ConnectButton.ToolTip = selected?.Connected == true ? "断开并重新连接选中的手机或平板" : null;
            ConnectButton.IsEnabled = selected != null && !selected.Busy && outputReady;
            DisconnectButton.IsEnabled = selected != null && (selected.Busy || selected.Connected);
            DisconnectButton.Content = selected?.Busy == true ? "取消当前" : "断开当前";
            ConnectAllButton.IsEnabled = outputReady && phones.Any(p => !controller.Device(p.Id).Connected && !controller.Device(p.Id).Busy);
            DisconnectAllButton.IsEnabled = controller.Busy || controller.Connected;
            PhoneList.IsEnabled = true;
            RefreshButton.IsEnabled = !controller.Busy;
            EmptyPhones.Visibility = phones.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (tray != null) tray.Text = $"蓝牙音频接收器 · 已连接 {controller.ConnectedCount} 台";
            string log = controller.Status + " | " + controller.OutputStatus + " | " + string.Join("; ", phones.Select(p => p.Name+": "+p.Status));
            if (log != lastLog) { lastLog = log; Storage.Log(log); }
        }
        finally { rendering = false; }
    }
    private void Persist()
    {
        preferences.OutputId = controller.TargetId;
        preferences.LockOutput = controller.LockEnabled;
        var target = controller.Outputs.FirstOrDefault(d => d.Id == controller.TargetId);
        if (target != null) preferences.OutputName = target.Name;
        if (!smoke) Storage.Save(preferences);
    }
    private async void ConnectClick(object sender, RoutedEventArgs e)
    {
        if (PhoneList.SelectedItem is not PhoneDevice phone) return;
        if (controller.Device(phone.Id).Connected) await controller.RecoverAsync(phone.Id);
        else await controller.ConnectAsync(phone.Id);
    }
    private void DisconnectClick(object sender, RoutedEventArgs e) { if(PhoneList.SelectedItem is PhoneDevice phone) controller.StopDevice(phone.Id); }
    private async void ConnectAllClick(object sender, RoutedEventArgs e) => await controller.ConnectAllAsync(phones.Select(p=>p.Id).ToArray());
    private void DisconnectAllClick(object sender, RoutedEventArgs e) => controller.Stop();
    private void RefreshClick(object sender, RoutedEventArgs e) { controller.Refresh(); StartWatcher(); }
    private void PhoneSelected(object sender, SelectionChangedEventArgs e)
    {
        if (controller == null || rendering) return;
        if (PhoneList.SelectedItem is PhoneDevice phone) { preferences.PhoneId = phone.Id; Persist(); }
        Render();
    }
    private void OutputSelected(object sender, SelectionChangedEventArgs e)
    {
        if (rendering || controller == null) return;
        if (OutputList.SelectedItem is OutputDevice output) { controller.SetTarget(output.Id); Persist(); }
    }
    private void LockChanged(object sender, RoutedEventArgs e)
    {
        if (rendering || controller == null) return;
        bool requested = LockCheck.IsChecked == true;
        if (requested && controller.TargetId == null && controller.ActualId != null) controller.SetTarget(controller.ActualId);
        controller.EnableLock(requested);
        Persist();
    }
    private void UpdateSourceVolumes()
    {
        syncingVolumes=true;
        try
        {
            var names=phones.Select(p=>p.Name).ToArray();
            foreach(var phone in phones)
            {
                if(!controller.Device(phone.Id).Connected)
                {
                    phone.VolumeAvailable=false;phone.Peak=0;phone.VolumeHint="连接并播放后调节独立音量";
                    appliedVolumeSessions.Remove(phone.Id);continue;
                }
                try
                {
                    var state=sourceVolumes.Access(phone.Name,names);
                    phone.VolumeAvailable=state!=null;
                    if (state == null)
                    {
                        phone.Status = phone.Activity.Observe(null, Environment.TickCount64);
                        appliedVolumeSessions.Remove(phone.Id);
                        phone.Peak = 0;
                        phone.VolumeHint = "等待可单独识别的音频会话";
                        continue;
                    }
                    if(!appliedVolumeSessions.TryGetValue(phone.Id,out var key) || key!=state.SessionKey)
                    {
                        if(preferences.DeviceVolumes.TryGetValue(phone.Id,out var saved))
                            state=sourceVolumes.Access(phone.Name,names,saved.Volume,saved.Muted)??state;
                        appliedVolumeSessions[phone.Id]=state.SessionKey;
                    }
                    phone.Status = phone.Activity.Observe(state, Environment.TickCount64);
                    phone.Volume=state.Volume*100;phone.Muted=state.Muted;phone.Peak=state.Peak*100;
                    phone.VolumeHint=state.Muted?"此设备已静音":state.Volume>=0.999f?"已达原始音量；仍偏小请调高手机媒体音量或右侧总音量":"只调节这台设备，不改变其他设备音量";
                }
                catch (Exception ex)
                {
                    phone.Status = phone.Activity.ReadFailed();
                    phone.Peak = 0;
                    phone.VolumeAvailable = false;
                    phone.VolumeHint = "读取音量失败：" + ex.Message;
                }
            }
        }
        finally{syncingVolumes=false;}
    }
    private void SourceVolumeChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(syncingVolumes || rendering || sender is not Slider slider || slider.DataContext is not PhoneDevice phone || !phone.VolumeAvailable)return;
        ApplySourceVolume(phone,(float)(e.NewValue/100),e.NewValue==0);
    }
    private void SourceMuteChanged(object sender,RoutedEventArgs e)
    {
        if(syncingVolumes || rendering || sender is not CheckBox box || box.DataContext is not PhoneDevice phone || !phone.VolumeAvailable)return;
        ApplySourceVolume(phone,(float)(phone.Volume/100),box.IsChecked==true);
    }
    private void ApplySourceVolume(PhoneDevice phone,float volume,bool muted)
    {
        try
        {
            var state=sourceVolumes.Access(phone.Name,phones.Select(p=>p.Name).ToArray(),volume,muted);
            if(state==null){phone.VolumeAvailable=false;phone.VolumeHint="无法唯一识别这台设备的音频会话，未更改音量";return;}
            preferences.DeviceVolumes[phone.Id]=new DeviceVolumePreference{Volume=state.Volume,Muted=state.Muted};
            if(!smoke)Storage.Save(preferences);
            syncingVolumes=true;
            try{phone.Volume=state.Volume*100;phone.Muted=state.Muted;}finally{syncingVolumes=false;}
        }
        catch(Exception ex){phone.VolumeHint="设置音量失败："+ex.Message;}
    }
    private void MasterVolumeChanged(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(syncingVolumes || controller==null || controller.ActualId==null)return;
        try{health.SetVolume(controller.ActualId,(float)(e.NewValue/100));}
        catch(Exception ex){AudioHint.Text="设置总音量失败："+ex.Message;}
    }
    private void UpdateMeter()
    {
        try
        {
            if (controller.ActualId == null) { AudioLevel.Value = 0; AudioHint.Text = "没有可用的实际输出"; return; }
            var state = health.Read(controller.ActualId);
            AudioLevel.Value = Math.Min(100, state.Peak * 100);
            if (state.Peak > 0.0001f) lastSignal = DateTime.UtcNow;
            VolumeText.Text = $"{state.Volume:P0}" + (state.Muted ? " · 已静音" : "");
            syncingVolumes = true;
            try { MasterVolumeSlider.Value = state.Volume * 100; } finally { syncingVolumes = false; }
            UnmuteButton.Visibility = state.Muted || state.Volume < 0.01f ? Visibility.Visible : Visibility.Collapsed;
            AudioHint.Text = state.Muted || state.Volume < 0.01f ? "当前输出静音或音量为 0，点击取消静音。" :
                (DateTime.UtcNow-lastSignal).TotalSeconds < 2 ? "当前电脑输出有音频信号（含其他应用声音）" :
                controller.Connected ? "尚未检测到输出信号；检查手机媒体输出和音量混合器。" : "等待播放 · 电平显示整个电脑的当前输出";
        }
        catch(Exception ex) { AudioHint.Text="音频检测失败："+ex.Message; AudioLevel.Value=0; }
    }
    private async void TestAudioClick(object sender, RoutedEventArgs e)
    {
        if(controller.ActualId==null)return;
        TestAudioButton.IsEnabled=false;
        try { await health.TestAsync(controller.ActualId); }
        catch(Exception ex) { MessageBox.Show(this,"测试音播放失败："+ex.Message,"音频诊断"); }
        finally { TestAudioButton.IsEnabled=true; }
    }
    private void UnmuteClick(object sender, RoutedEventArgs e)
    {
        try { if(controller.ActualId!=null)health.Unmute(controller.ActualId); UpdateMeter(); }
        catch(Exception ex) { MessageBox.Show(this,ex.Message,"取消静音失败"); }
    }
    private void MixerClick(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:apps-volume") {UseShellExecute=true}); }
        catch(Exception ex) { MessageBox.Show(this,ex.Message,"无法打开音量混合器"); }
    }
    private void DiagnoseClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var report=new { Time=DateTimeOffset.Now, controller.ActualId, controller.TargetId,controller.LockEnabled,
                Connections=controller.Connections.Select(c=>new {c.Id,c.Busy,c.Connected,c.Status}).ToArray(),Endpoints=health.Diagnose() };
            System.IO.Directory.CreateDirectory(Storage.DirectoryPath);
            string path=System.IO.Path.Combine(Storage.DirectoryPath,"audio-report.json");
            System.IO.File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(report,new System.Text.Json.JsonSerializerOptions{WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
            Process.Start(new ProcessStartInfo("notepad.exe", "\""+path+"\""){UseShellExecute=true});
        }
        catch(Exception ex){ MessageBox.Show(this,ex.Message,"音频诊断失败"); }
    }
    private void BluetoothSettingsClick(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") {UseShellExecute=true}); }
        catch(Exception ex) { MessageBox.Show(this, ex.Message, "无法打开设置"); }
    }
    private void MoreClick(object sender, RoutedEventArgs e)
    {
        var menu = MoreButton.ContextMenu;
        menu.PlacementTarget = MoreButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }
    private void HelpClick(object sender, RoutedEventArgs e)
    {
        new HelpWindow { Owner = this }.ShowDialog();
    }
    private void CreateTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("打开窗口", null, (_, _) => ShowFromTray());
        menu.Items.Add("断开全部音频", null, (_, _) => controller.Stop());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出", null, (_, _) => Exit());
        using (var stream = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream)
            trayIcon = new Icon(stream,32,32);
        tray = new Forms.NotifyIcon {Icon=trayIcon, Text="蓝牙音频接收器", Visible=true, ContextMenuStrip=menu};
        tray.DoubleClick += (_, _) => ShowFromTray();
    }
    public void ShowFromTray()
    {
        if (exiting) return;
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        SetForegroundWindow(new System.Windows.Interop.WindowInteropHelper(this).Handle);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    internal string RunSmokeChecks()
    {
        if (!smoke) throw new InvalidOperationException("只能在自检模式执行。");
        if (MoreButton.ContextMenu.IsOpen) throw new InvalidOperationException("更多菜单应默认收起。");
        MoreClick(MoreButton, new RoutedEventArgs());
        ToolsMenu.IsSubmenuOpen = true;
        if (!MoreButton.ContextMenu.IsOpen || !ToolsMenu.Items.Contains(TestAudioButton))
            throw new InvalidOperationException("诊断工具未正确加载。");
        ToolsMenu.IsSubmenuOpen = false;
        MoreButton.ContextMenu.IsOpen = false;
        if (phones.Count > 0) PhoneList.SelectedIndex = 0;
        if (controller.TargetId != null && Enumerable.Range(0,3).All(role => audio.Default(role) == controller.TargetId))
        {
            LockCheck.IsChecked = true;
            if (!controller.LockEnabled || !controller.LockVerified) throw new InvalidOperationException("界面锁定开关未生效。");
            LockCheck.IsChecked = false;
            if (controller.LockEnabled) throw new InvalidOperationException("界面解锁开关未生效。");
            LockCheck.IsChecked = true;
        }
        preferences.TrayTipShown = true;
        Close();
        if (IsVisible || tray?.Visible != true) throw new InvalidOperationException("关闭窗口后托盘未保持运行。");
        ShowFromTray();
        if (!IsVisible) throw new InvalidOperationException("托盘恢复窗口失败。");
        return $"UI loaded; phones={phones.Count}; outputs={controller.Outputs.Count}; lockVerified={controller.LockVerified}; close-to-tray=PASS; reopen=PASS; settings writes disabled.";
    }
    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        if (exiting) return;
        e.Cancel = true;
        Hide();
        if (!preferences.TrayTipShown)
        {
            tray?.ShowBalloonTip(5000,"蓝牙音频接收器仍在运行","声音会继续播放。右键托盘图标选择“退出”可完全关闭。",Forms.ToolTipIcon.Info);
            preferences.TrayTipShown = true;
            Persist();
        }
    }
    public void Exit()
    {
        if (exiting) return;
        exiting = true;
        timer.Stop();
        meterTimer.Stop();
        health.Dispose();
        sourceVolumes.Dispose();
        StopWatcher();
        audio.Changed -= OnAudioChanged;
        try { controller.Dispose(); } catch(Exception ex) { Storage.Log("退出清理：" + ex); }
        tray?.ContextMenuStrip?.Dispose();
        tray?.Dispose();
        trayIcon?.Dispose();
        Close();
        Application.Current.Shutdown();
    }
}
