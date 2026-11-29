using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.CoreAudioApi;

namespace BluetoothReceiver;

public sealed record SourceVolume(float Volume, bool Muted, float Peak, bool Active, string OutputName, string SessionKey);
public sealed class DeviceVolume : IDisposable
{
    private readonly MMDeviceEnumerator enumerator = new();
    // Never identify by svchost PID: independent Bluetooth devices can share that process.
    public static bool Matches(string sessionName, string phoneName, IEnumerable<string> allNames)
    {
        if (string.IsNullOrWhiteSpace(phoneName) || allNames.Count(n => string.Equals(n, phoneName, StringComparison.OrdinalIgnoreCase)) != 1) return false;
        return sessionName.EndsWith("(" + phoneName + " A2DP SNK)", StringComparison.OrdinalIgnoreCase)
            || sessionName.Equals(phoneName + " A2DP SNK", StringComparison.OrdinalIgnoreCase);
    }
    public SourceVolume? Access(string phoneName, string[] allNames, float? volume = null, bool? mute = null)
    {
        var matches = new List<(MMDevice Device, AudioSessionControl Session)>();
        var devices = new List<MMDevice>();
        try
        {
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                devices.Add(device);
                var manager = device.AudioSessionManager;
                manager.RefreshSessions();
                for(int i=0;i<manager.Sessions.Count;i++)
                {
                    var session=manager.Sessions[i];
                    if (session.State != NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired && Matches(session.DisplayName,phoneName,allNames)) matches.Add((device,session));
                    else session.Dispose();
                }
            }
            // A single unambiguous session is required; do not affect another app or device.
            if(matches.Count != 1) return null;
            var found=matches[0];
            var control=found.Session.SimpleAudioVolume;
            if(volume.HasValue) control.Volume=Math.Clamp(volume.Value,0f,1f);
            if(mute.HasValue) control.Mute=mute.Value;
            return new(control.Volume,control.Mute,found.Session.AudioMeterInformation.MasterPeakValue,found.Session.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive,found.Device.FriendlyName,found.Session.GetSessionInstanceIdentifier);
        }
        finally
        {
            foreach(var item in matches)item.Session.Dispose();
            foreach(var device in devices)device.Dispose();
        }
    }
    public void Dispose()=>enumerator.Dispose();
}
