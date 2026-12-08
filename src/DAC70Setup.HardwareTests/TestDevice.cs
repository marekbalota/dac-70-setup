using DAC70Setup.Core.Interfaces;
using DAC70Setup.Core.Models;
using DAC70Setup.Transport.Usb;

namespace DAC70Setup.HardwareTests;

public static class TestDevice
{
    public static IDac70Transport Transport { get; } = new UsbTransport();

    /// <summary>
    /// Skips the test when no DAC-70 is attached.
    /// </summary>
    public static async Task<Dac70Device> FindAsync(CancellationToken cancellationToken)
    {
        var device = await Transport.DiscoverAsync(cancellationToken).FirstOrDefaultAsync(cancellationToken);

        if (device == null)
        {
            Assert.Skip("No DAC-70 is attached.");
        }

        return device;
    }

    /// <summary>
    /// Skips the test when no DAC-70 is attached.
    /// </summary>
    public static async Task<IDac70Connection> ConnectAsync(CancellationToken cancellationToken)
    {
        var device = await FindAsync(cancellationToken);

        return await Transport.ConnectAsync(device, cancellationToken);
    }
}