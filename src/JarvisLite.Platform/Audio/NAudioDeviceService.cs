using JarvisLite.Core;
using JarvisLite.Core.Abstractions;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace JarvisLite.Platform.Audio;

/// <summary>
/// Windows input-device layer over the WASAPI MMDevice API (via NAudio). Enumerates only Active capture
/// endpoints, exposes the default + default-communications inputs, applies the saved-pref fallback chain,
/// and refreshes automatically on hot-plug (AirPods connect/disconnect, default-device changes).
/// </summary>
public sealed class NAudioDeviceService : IAudioDeviceService, IMMNotificationClient
{
    private readonly object _gate = new();
    private readonly object _refreshGate = new();
    private readonly MMDeviceEnumerator _enumerator = new();

    private IReadOnlyList<AudioDevice> _devices = Array.Empty<AudioDevice>();
    private MicrophoneSelection _selection = new(null, "not initialised");
    private string? _savedId;

    public NAudioDeviceService(string? savedSelectionId)
    {
        _savedId = string.IsNullOrWhiteSpace(savedSelectionId) ? null : savedSelectionId;
        try
        {
            _enumerator.RegisterEndpointNotificationCallback(this);
        }
        catch
        {
            // Notifications are a nicety; manual Refresh still works without them.
        }

        RefreshDevices();
    }

    public event EventHandler? DevicesChanged;

    public string SelectionReason
    {
        get { lock (_gate) { return _selection.Reason; } }
    }

    public string? SavedSelectionId
    {
        get { lock (_gate) { return _savedId; } }
    }

    public IReadOnlyList<AudioDevice> ListInputDevices()
    {
        lock (_gate)
        {
            return _devices;
        }
    }

    public AudioDevice? GetDefaultInputDevice()
    {
        lock (_gate)
        {
            return _devices.FirstOrDefault(d => d.IsDefault);
        }
    }

    public AudioDevice? GetDefaultCommunicationsInputDevice()
    {
        lock (_gate)
        {
            return _devices.FirstOrDefault(d => d.IsDefaultCommunications);
        }
    }

    public AudioDevice? GetSelectedInputDevice()
    {
        lock (_gate)
        {
            return _selection.Device;
        }
    }

    public void SetSelectedInputDevice(string? deviceId)
    {
        lock (_gate)
        {
            _savedId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId;
        }

        RefreshDevices();
    }

    public void RefreshDevices()
    {
        // Serialize enumeration (the COM enumerator is not safe for concurrent use).
        lock (_refreshGate)
        {
            var list = new List<AudioDevice>();
            string? defaultId = TryGetDefaultId(Role.Multimedia);
            string? commsId = TryGetDefaultId(Role.Communications);

            try
            {
                foreach (var device in _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                {
                    using (device)
                    {
                        var id = device.ID;
                        string name;
                        try
                        {
                            name = device.FriendlyName;
                        }
                        catch
                        {
                            name = id;
                        }

                        list.Add(new AudioDevice(
                            id, name, IsActive: true,
                            IsDefault: id == defaultId,
                            IsDefaultCommunications: id == commsId));
                    }
                }
            }
            catch
            {
                // Leave whatever we collected; selection will fall through to "none" if empty.
            }

            string? savedId;
            lock (_gate)
            {
                savedId = _savedId;
                _devices = list;
                _selection = MicrophoneSelector.Select(list, savedId, defaultId, commsId);
            }
        }

        DevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    private string? TryGetDefaultId(Role role)
    {
        try
        {
            using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, role);
            return device.ID;
        }
        catch
        {
            // No default for this role (e.g. no capture devices at all).
            return null;
        }
    }

    public void Dispose()
    {
        try
        {
            _enumerator.UnregisterEndpointNotificationCallback(this);
        }
        catch
        {
            // ignore
        }

        _enumerator.Dispose();
    }

    // --- IMMNotificationClient (fires on an OS thread; refresh off-thread to avoid COM re-entrancy) ---

    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => SafeRefresh();

    public void OnDeviceAdded(string pwstrDeviceId) => SafeRefresh();

    public void OnDeviceRemoved(string deviceId) => SafeRefresh();

    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (flow == DataFlow.Capture)
        {
            SafeRefresh();
        }
    }

    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key)
    {
        // Ignore: too chatty, and names/states are re-read on the next refresh.
    }

    private void SafeRefresh() => Task.Run(() =>
    {
        try
        {
            RefreshDevices();
        }
        catch
        {
            // ignore
        }
    });
}
