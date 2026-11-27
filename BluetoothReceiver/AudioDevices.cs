using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
namespace BluetoothReceiver;
public sealed record OutputDevice(string Id, string Name) { public override string ToString()=>Name; }
public interface IAudioOutput : IDisposable
{
    event Action? Changed;
    IReadOnlyList<OutputDevice> List();
    string? Default(int role);
    void SetDefault(string id);
}
public sealed class AudioDevices : IAudioOutput
{
    private readonly MMDeviceEnumerator enumerator = new();
    private readonly Notification notification;
    public event Action? Changed;
    public AudioDevices()
    {
        notification=new Notification(()=>Changed?.Invoke());
        enumerator.RegisterEndpointNotificationCallback(notification);
    }
    public IReadOnlyList<OutputDevice> List()
    {
        var result=new List<OutputDevice>();
        foreach(var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render,DeviceState.Active))
            using(device)result.Add(new OutputDevice(device.ID,device.FriendlyName));
        return result;
    }
    public string? Default(int role)
    {
        try { using var device=enumerator.GetDefaultAudioEndpoint(DataFlow.Render,(Role)role); return device.ID; }
        catch(COMException ex) when(ex.HResult==unchecked((int)0x80070490)) { return null; }
    }
    public void SetDefault(string id)
    {
        var policy = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            for (int role = 0; role < 3; role++)
                if (Default(role) != id) Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, role));
            for (int role = 0; role < 3; role++)
                if (Default(role) != id) throw new InvalidOperationException("Windows 未保持指定播放输出。");
        }
        finally { Marshal.ReleaseComObject(policy); }
    }
    public void ProbePolicy()
    {
        var policy = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            // Exercise the real setter without changing the user's chosen device for any role.
            for (int role = 0; role < 3; role++)
            {
                string? original = Default(role);
                if (original == null) continue;
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(original, role));
                if (Default(role) != original) throw new InvalidOperationException("默认输出回读不一致。");
            }
        }
        finally { Marshal.ReleaseComObject(policy); }
    }
    public void Dispose() { enumerator.UnregisterEndpointNotificationCallback(notification); enumerator.Dispose(); }
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    private sealed class Notification(Action changed) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(string id,DeviceState state)=>changed();
        public void OnDeviceAdded(string id)=>changed();
        public void OnDeviceRemoved(string id)=>changed();
        public void OnDefaultDeviceChanged(DataFlow flow,Role role,string id){if(flow==DataFlow.Render)changed();}
        public void OnPropertyValueChanged(string id,PropertyKey key)=>changed();
    }
}
[ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] internal class PolicyConfigClient { }
[ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPolicyConfig
{
    [PreserveSig] int GetMixFormat(IntPtr id, IntPtr format);
    [PreserveSig] int GetDeviceFormat(IntPtr id, int defaultFormat, IntPtr format);
    [PreserveSig] int ResetDeviceFormat(IntPtr id);
    [PreserveSig] int SetDeviceFormat(IntPtr id, IntPtr endpoint, IntPtr mix);
    [PreserveSig] int GetProcessingPeriod(IntPtr id, int defaultPeriod, IntPtr period, IntPtr minimum);
    [PreserveSig] int SetProcessingPeriod(IntPtr id, IntPtr period);
    [PreserveSig] int GetShareMode(IntPtr id, IntPtr mode);
    [PreserveSig] int SetShareMode(IntPtr id, IntPtr mode);
    [PreserveSig] int GetPropertyValue(IntPtr id, IntPtr key, IntPtr value);
    [PreserveSig] int SetPropertyValue(IntPtr id, IntPtr key, IntPtr value);
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    [PreserveSig] int SetEndpointVisibility(IntPtr id, int visible);
}
