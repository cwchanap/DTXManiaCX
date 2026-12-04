using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DTXMania.Game.Lib.Input.Midi;

public sealed class MidiInputSource : IInputSource
{
    private readonly object _sync = new();
    private readonly object _refreshSync = new();
    private readonly IMidiDeviceBackend _backend;
    private readonly MidiVelocityFilter _velocityFilter;
    private readonly ILogger<MidiInputSource> _logger;
    private readonly Func<long> _clock;
    private readonly Dictionary<string, IMidiInputDevice> _devices = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<QueuedMidiNote> _pendingNotes = new();
    private readonly HashSet<AcceptedNoteKey> _acceptedPressedNotes = new();
    private bool _disposed;

    /// <param name="clock">
    /// Stamps each note when it arrives on the device thread; defaults to <see cref="InputClock.Now"/>.
    /// </param>
    public MidiInputSource(
        IMidiDeviceBackend backend,
        Func<int, int> thresholdProvider,
        ILogger<MidiInputSource>? logger = null,
        Func<long>? clock = null)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _velocityFilter = new MidiVelocityFilter(thresholdProvider ?? throw new ArgumentNullException(nameof(thresholdProvider)));
        _logger = logger ?? NullLogger<MidiInputSource>.Instance;
        _clock = clock ?? InputClock.Now;
    }

    public string Name => "MIDI";

    public bool IsAvailable
    {
        get
        {
            lock (_sync)
            {
                return _devices.Count > 0;
            }
        }
    }

    /// <summary>
    /// Gets the current number of active MIDI devices without exposing device names or identifiers.
    /// </summary>
    public int DeviceCount
    {
        get
        {
            lock (_sync)
            {
                return _devices.Count;
            }
        }
    }

    public IReadOnlyList<string> DeviceNames
    {
        get
        {
            lock (_sync)
            {
                return _devices.Values
                    .Select(device => device.Name)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToList();
            }
        }
    }

    public void Initialize()
    {
        if (_disposed)
            return;

        RefreshDevices();
    }

    public IEnumerable<ButtonState> Update()
    {
        if (_disposed)
            yield break;

        while (_pendingNotes.TryDequeue(out var queuedNote))
        {
            ButtonState? state;
            lock (_sync)
            {
                if (_disposed)
                    yield break;

                state = ProcessNote(queuedNote);
            }

            if (state != null)
                yield return state;
        }
    }

    public IEnumerable<ButtonState> GetPressedButtons()
    {
        if (_disposed)
            yield break;

        List<int> notes;
        lock (_sync)
        {
            notes = _acceptedPressedNotes
                .Select(key => key.NoteNumber)
                .Distinct()
                .OrderBy(note => note)
                .ToList();
        }

        foreach (var note in notes)
            yield return new ButtonState(KeyBindings.CreateMidiButtonId(note), true, 1.0f);
    }

    /// <summary>
    /// Clears any pending injected note events and accepted-press state so they cannot leak
    /// across stage transitions (e.g. a note injected near the end of one song replaying in the
    /// next). Called from the owning input manager's injected-state cleanup alongside the
    /// keyboard/injected-button cleanup so all injected input types are reset consistently.
    /// </summary>
    /// <remarks>
    /// Both the pending-note drain and the accepted-press reset run under <see cref="_sync"/>,
    /// and <see cref="OnNoteReceived"/> also enqueues under <see cref="_sync"/>. This closes the
    /// TOCTOU window where a note arriving on the MIDI device thread between the drain and the
    /// accepted-state clear could survive the reset and leak into the next stage.
    /// </remarks>
    public void ClearInjectedNotes()
    {
        lock (_sync)
        {
            while (_pendingNotes.TryDequeue(out _)) { }
            _acceptedPressedNotes.Clear();
        }
    }

    public void RefreshDevices()
    {
        lock (_refreshSync)
        {
            RefreshDevicesCore();
        }
    }

    private void RefreshDevicesCore()
    {
        if (_disposed)
            return;

        IReadOnlyList<IMidiInputDevice> discoveredDevices;
        try
        {
            discoveredDevices = _backend.GetInputDevices() ?? Array.Empty<IMidiInputDevice>();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to enumerate MIDI input devices.");
            discoveredDevices = Array.Empty<IMidiInputDevice>();
        }

        var discoveredDeviceGroups = GroupDevicesByStableId(discoveredDevices);
        List<IMidiInputDevice> devicesToRemove;
        var devicesToDispose = new List<IMidiInputDevice>();
        var devicesToStart = new List<(string StableId, IMidiInputDevice Device)>();

        lock (_sync)
        {
            if (_disposed)
                return;

            var discoveredStableIds = discoveredDeviceGroups.Keys.ToHashSet(StringComparer.Ordinal);
            var removedStableIds = _devices.Keys
                .Where(stableId => !discoveredStableIds.Contains(stableId))
                .ToList();

            devicesToRemove = removedStableIds
                .Select(stableId => _devices[stableId])
                .ToList();

            foreach (var stableId in removedStableIds)
            {
                _devices.Remove(stableId);
                _acceptedPressedNotes.RemoveWhere(key => key.DeviceStableId == stableId);
            }

            foreach (var (stableId, devices) in discoveredDeviceGroups)
            {
                if (_devices.TryGetValue(stableId, out var activeDevice))
                {
                    devicesToDispose.AddRange(devices.Where(device => !ReferenceEquals(device, activeDevice)));
                    continue;
                }

                devicesToStart.Add((stableId, devices[0]));
                devicesToDispose.AddRange(devices.Skip(1));
            }
        }

        foreach (var device in devicesToRemove)
            StopAndDisposeDevice(device);

        foreach (var device in devicesToDispose)
            StopAndDisposeDevice(device);

        foreach (var (stableId, device) in devicesToStart)
            TryStartAndTrackDevice(stableId, device);
    }

    public void Dispose()
    {
        List<IMidiInputDevice> devices;
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            devices = _devices.Values.ToList();
            _devices.Clear();
            _acceptedPressedNotes.Clear();
        }

        while (_pendingNotes.TryDequeue(out _))
        {
        }

        foreach (var device in devices)
            StopAndDisposeDevice(device);

        GC.SuppressFinalize(this);
    }

    private Dictionary<string, List<IMidiInputDevice>> GroupDevicesByStableId(IReadOnlyList<IMidiInputDevice> devices)
    {
        var groups = new Dictionary<string, List<IMidiInputDevice>>(StringComparer.Ordinal);

        foreach (var device in devices)
        {
            if (string.IsNullOrWhiteSpace(device.StableId))
            {
                StopAndDisposeDevice(device);
                continue;
            }

            if (!groups.TryGetValue(device.StableId, out var deviceGroup))
            {
                deviceGroup = new List<IMidiInputDevice>();
                groups.Add(device.StableId, deviceGroup);
            }

            deviceGroup.Add(device);
        }

        return groups;
    }

    private void TryStartAndTrackDevice(string stableId, IMidiInputDevice device)
    {
        try
        {
            device.NoteReceived += OnNoteReceived;
            device.Start();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to start MIDI input device {DeviceName}.", device.Name);
            device.NoteReceived -= OnNoteReceived;
            StopAndDisposeDevice(device);
            return;
        }

        lock (_sync)
        {
            if (_disposed)
            {
                device.NoteReceived -= OnNoteReceived;
                StopAndDisposeDevice(device);
                return;
            }

            _devices[stableId] = device;
        }
    }

    private void StopAndDisposeDevice(IMidiInputDevice device)
    {
        device.NoteReceived -= OnNoteReceived;

        try
        {
            device.Stop();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to stop MIDI input device {DeviceName}.", device.Name);
        }

        try
        {
            device.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to dispose MIDI input device {DeviceName}.", device.Name);
        }
    }

    private ButtonState? ProcessNote(QueuedMidiNote queuedNote)
    {
        var note = queuedNote.Note;
        if (!_devices.TryGetValue(note.DeviceStableId, out var activeDevice) ||
            !ReferenceEquals(activeDevice, queuedNote.SourceDevice))
        {
            return null;
        }

        var key = new AcceptedNoteKey(note.DeviceStableId, note.NoteNumber);

        if (note.IsPressed)
        {
            if (!_velocityFilter.ShouldAcceptPress(note.NoteNumber, note.Velocity))
                return null;

            _acceptedPressedNotes.Add(key);
            // Clamp the raw velocity to the valid MIDI range [0,127] before normalizing so a
            // misbehaving/injected backend cannot produce a ButtonState.Velocity above 1.0f.
            var clampedVelocity = Math.Max(0, Math.Min(127, note.Velocity));
            return new ButtonState(
                KeyBindings.CreateMidiButtonId(note.NoteNumber), true, clampedVelocity / 127f, queuedNote.Timestamp);
        }

        if (!_acceptedPressedNotes.Remove(key))
            return null;

        var noteStillPressed = _acceptedPressedNotes.Any(pressed => pressed.NoteNumber == note.NoteNumber);
        return noteStillPressed
            ? null
            : new ButtonState(KeyBindings.CreateMidiButtonId(note.NoteNumber), false, 0.0f, queuedNote.Timestamp);
    }

    private void OnNoteReceived(object? sender, MidiNoteEventArgs e)
    {
        if (_disposed)
            return;

        if (sender is not IMidiInputDevice sourceDevice)
            return;

        // Stamp on arrival so the hit is judged when it happened, not when the frame drains it.
        var timestamp = _clock();

        // Enqueue under _sync so the drain in ClearInjectedNotes() is atomic w.r.t. note arrival.
        // The double-checked _disposed guard handles the dispose race: if Dispose() set the flag
        // after the unlocked check above, the in-lock recheck drops the note.
        lock (_sync)
        {
            if (_disposed)
                return;

            _pendingNotes.Enqueue(new QueuedMidiNote(sourceDevice, e, timestamp));
        }
    }

    private readonly record struct QueuedMidiNote(IMidiInputDevice SourceDevice, MidiNoteEventArgs Note, long Timestamp);

    private readonly record struct AcceptedNoteKey(string DeviceStableId, int NoteNumber);
}
