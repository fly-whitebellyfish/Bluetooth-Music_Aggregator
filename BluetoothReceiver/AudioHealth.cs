using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace BluetoothReceiver;
public sealed record OutputHealth(bool Muted, float Volume, float Peak);
public sealed record SessionHealth(string Name, uint ProcessId, string Process, string State, bool Muted, float Volume, float Peak);
public sealed record EndpointHealth(string Id, string Name, OutputHealth Output, IReadOnlyList<SessionHealth> Sessions);
public sealed class AudioHealth : IDisposable
{
    private readonly NAudio.CoreAudioApi.MMDeviceEnumerator enumerator = new();
    public OutputHealth Read(string id)
    {
        using var device = enumerator.GetDevice(id);
        return new(device.AudioEndpointVolume.Mute, device.AudioEndpointVolume.MasterVolumeLevelScalar, device.AudioMeterInformation.MasterPeakValue);
    }
    public IReadOnlyList<EndpointHealth> Diagnose()
    {
        var endpoints = new List<EndpointHealth>();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                var sessions = new List<SessionHealth>();
                var manager = device.AudioSessionManager;
                manager.RefreshSessions();
                for (int i=0; i<manager.Sessions.Count; i++)
                {
                    using var session = manager.Sessions[i];
                    string process = "系统";
                    try { using var p = Process.GetProcessById((int)session.GetProcessID); process = p.ProcessName; } catch { }
                    sessions.Add(new(session.DisplayName,session.GetProcessID,process,session.State.ToString(),session.SimpleAudioVolume.Mute,session.SimpleAudioVolume.Volume,session.AudioMeterInformation.MasterPeakValue));
                }
                endpoints.Add(new(device.ID,device.FriendlyName,new(device.AudioEndpointVolume.Mute,device.AudioEndpointVolume.MasterVolumeLevelScalar,device.AudioMeterInformation.MasterPeakValue),sessions));
            }
        }
        return endpoints;
    }
    public void Unmute(string id)
    {
        using var device = enumerator.GetDevice(id);
        device.AudioEndpointVolume.Mute = false;
        if (device.AudioEndpointVolume.MasterVolumeLevelScalar < 0.01f) device.AudioEndpointVolume.MasterVolumeLevelScalar = 0.2f;
    }
    public void SetVolume(string id, float scalar)
    {
        using var device = enumerator.GetDevice(id);
        device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(scalar,0f,1f);
        if(scalar > 0) device.AudioEndpointVolume.Mute = false;
    }
    public async Task TestAsync(string id)
    {
        using var device = enumerator.GetDevice(id);
        using var output = new WasapiOut(device, AudioClientShareMode.Shared, true, 100);
        var signal = new SignalGenerator(48000,2) { Frequency=660, Gain=0.08, Type=SignalGeneratorType.Sin }.Take(TimeSpan.FromSeconds(1));
        output.Init(signal.ToWaveProvider()); output.Play();
        await Task.Delay(1300); output.Stop();
    }
    public void Dispose() => enumerator.Dispose();
}
