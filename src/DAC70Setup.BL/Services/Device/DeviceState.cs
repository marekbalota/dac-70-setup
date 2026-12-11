namespace DAC70Setup.BL.Services.Device;

public enum DeviceState
{
    /// <summary>
    /// This platform supports no transport.
    /// </summary>
    NoTransport,

    Disconnected,

    ChoiceRequired,

    /// <summary>
    /// The selected device was unplugged. No device is selected on its own until one is plugged in.
    /// </summary>
    SelectionLost,

    PermissionRequired,

    Ready,

    Sending,

    Downloading,

    /// <summary>
    /// The user cancelled a send after some values were written. The device can be used again.
    /// </summary>
    SendCancelled,

    /// <summary>
    /// The device could not be opened, or a download or factory reset failed.
    /// </summary>
    ConnectionFailed,

    /// <summary>
    /// A send failed partway. The progress shows how far it got.
    /// </summary>
    SendInterrupted,

    /// <summary>
    /// A send finished but the device kept other values for some settings.
    /// </summary>
    SendNotApplied
}
