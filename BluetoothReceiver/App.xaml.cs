using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Collections.Generic;
using Windows.Media.Audio;
using Windows.Devices.Enumeration;

namespace BluetoothReceiver;
public partial class App : Application
{
    private SingleInstance? instance;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--diagnose") || e.Args.Contains("--probe-connect") || e.Args.Contains("--probe-multi") || e.Args.Contains("--audio-health"))
        {
            try
            {
                using var audio = new AudioDevices();
                using var health = new AudioHealth();
                if (e.Args.Contains("--audio-health"))
                {
                    File.WriteAllText(e.Args.Last(), JsonSerializer.Serialize(health.Diagnose(), new JsonSerializerOptions {WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
                    Shutdown(0); return;
                }
                var devices = await DeviceInformation.FindAllAsync(AudioPlaybackConnection.GetDeviceSelector());
                audio.ProbePolicy();
                var probes = devices.Select(d =>
                {
                    using var connection = AudioPlaybackConnection.TryCreateFromId(d.Id);
                    return new { d.Id, d.Name, ConnectionCreated = connection != null };
                }).ToArray();
                var attempts = new List<object>();
                var multi = new List<object>();
                var retained = new List<(string Name, Receiver Receiver)>();
                if (e.Args.Contains("--probe-multi"))
                {
                    try
                    {
                        foreach(var device in devices)
                        {
                            var receiver = new Receiver(); retained.Add((device.Name,receiver));
                            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                            try { await receiver.OpenAsync(device.Id,timeout.Token); attempts.Add(new {device.Name,Opened=true,Error=""}); }
                            catch(Exception ex) { attempts.Add(new {device.Name,Opened=false,Error=ex.Message}); }
                        }
                        for(int sample=0;sample<20;sample++)
                        {
                            multi.Add(new { Time=DateTimeOffset.Now,Connections=retained.Select(r=>new {r.Name,Opened=r.Receiver.IsOpen}).ToArray(),Outputs=health.Diagnose() });
                            await System.Threading.Tasks.Task.Delay(500);
                        }
                    }
                    finally { foreach(var item in retained)item.Receiver.Dispose(); }
                }
                if (e.Args.Contains("--probe-connect"))
                {
                    foreach(var device in devices)
                    {
                        using var receiver = new Receiver();
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                        try { await receiver.OpenAsync(device.Id, timeout.Token); attempts.Add(new { device.Name, Opened=true, Error="" }); }
                        catch(Exception ex) { attempts.Add(new { device.Name, Opened=false, Error=ex.Message }); }
                    }
                }
                var report = new { PolicySetterVerified=true, Outputs = audio.List(), Defaults = Enumerable.Range(0,3).Select(audio.Default).ToArray(), Bluetooth = probes, ConnectionAttempts=attempts, Multi=multi };
                File.WriteAllText(e.Args.Last(), JsonSerializer.Serialize(report, new JsonSerializerOptions {WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
                Shutdown(0);
            }
            catch(Exception ex) { File.WriteAllText(e.Args.Last(), ex.ToString()); Shutdown(1); }
            return;
        }
        bool smoke = e.Args.Contains("--smoke");
        instance = smoke ? new SingleInstance("BluetoothReceiver.Smoke." + Environment.ProcessId) : new SingleInstance();
        if (!instance.IsFirst) { instance.ActivateExisting(); Shutdown(); return; }
        DispatcherUnhandledException += (_, args) =>
        {
            Storage.Log(args.Exception.ToString());
            MessageBox.Show("程序遇到异常，将停止音频并退出。详细信息已记录到日志。\n" + args.Exception.Message, "蓝牙音频接收器");
            args.Handled = true;
            if (MainWindow is BluetoothReceiver.MainWindow window) window.Exit();
            else Shutdown(1);
        };
        try
        {
            var window = new MainWindow(smoke);
            MainWindow = window;
            instance.Listen(() =>
            {
                if (!Dispatcher.HasShutdownStarted)
                    Dispatcher.BeginInvoke(() => { if (!Dispatcher.HasShutdownStarted) window.ShowFromTray(); });
            });
            SessionEnding += (_, _) => window.Exit();
            window.Show();
            if (smoke)
            {
                var timer = new DispatcherTimer {Interval=TimeSpan.FromSeconds(4)};
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    try
                    {
                        string result = window.RunSmokeChecks();
                        window.UpdateLayout();
                        var content = (FrameworkElement)VisualTreeHelper.GetChild(window,0);
                        var dpi = VisualTreeHelper.GetDpi(window);
                        var bitmap = new RenderTargetBitmap((int)(content.ActualWidth*dpi.DpiScaleX), (int)(content.ActualHeight*dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                        bitmap.Render(content);
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using(var file = File.Create(e.Args.Last())) encoder.Save(file);
                        File.WriteAllText(e.Args.Last()+".txt",result);
                    }
                    catch(Exception ex) { File.WriteAllText(e.Args.Last()+".txt",ex.ToString()); }
                    finally { window.Exit(); }
                };
                timer.Start();
            }
        }
        catch(Exception ex) { Storage.Log(ex.ToString()); MessageBox.Show("启动失败："+ex.Message, "蓝牙音频接收器"); Shutdown(1); }
    }
    protected override void OnExit(ExitEventArgs e) { instance?.Dispose(); base.OnExit(e); }
}
