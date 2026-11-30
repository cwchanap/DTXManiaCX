using DTXMania.Game.Lib.Input.Midi;

namespace DTXMania.Game.Lib.Input;

internal sealed class TestMidiDeviceBackend : IMidiDeviceBackend
{
    private IReadOnlyList<IMidiInputDevice> _devices;

    public TestMidiDeviceBackend(params IMidiInputDevice[] devices)
    {
        _devices = devices;
    }

    public int GetInputDevicesCallCount { get; private set; }

    public IReadOnlyList<IMidiInputDevice> GetInputDevices()
    {
        GetInputDevicesCallCount++;
        return _devices;
    }

    public void SetDevices(params IMidiInputDevice[] devices)
    {
        _devices = devices;
    }
}

internal sealed class TestMidiInputDevice : IMidiInputDevice
{
    public TestMidiInputDevice(string stableId, string name)
    {
        StableId = stableId;
        Name = name;
    }

    public string Name { get; }

    public string StableId { get; }

    public int StopCount { get; private set; }

    public int DisposeCount { get; private set; }

    /// <summary>
    /// Optional callback invoked inside <see cref="Dispose"/> so tests can
    /// observe collaborator state at the exact moment of disposal.
    /// </summary>
    public Action? OnDispose { get; set; }

    public event EventHandler<MidiNoteEventArgs>? NoteReceived;

    /// <summary>
    /// Raises <see cref="NoteReceived"/> as if the device delivered a note,
    /// letting tests drive real MIDI ingress through the input pipeline.
    /// </summary>
    public void EmitNote(int noteNumber, int velocity, bool isPressed)
    {
        NoteReceived?.Invoke(this, new MidiNoteEventArgs(StableId, noteNumber, velocity, isPressed));
    }

    public void Start()
    {
    }

    public void Stop()
    {
        StopCount++;
    }

    public void Dispose()
    {
        DisposeCount++;
        OnDispose?.Invoke();
    }
}
