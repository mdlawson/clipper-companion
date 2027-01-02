using HidSharp;
using Tombo.Core;
using Tombo.Formats;

namespace Tombo.Hid;

/// <summary>Finds and opens the real keyboard's vendor interface over USB.</summary>
public sealed class UsbKeyboard : KeyboardConnector
{
    private const uint VendorUsage = 0xff42_0001; // usage page 0xFF42, usage 1

    public override event EventHandler? DevicesChanged;

    public UsbKeyboard() => DeviceList.Local.Changed += (_, _) => DevicesChanged?.Invoke(this, EventArgs.Empty);

    public override bool IsPresent() => Find() is not null;

    internal override IHidTransport Open()
    {
        (HidDevice device, KeyboardModel model) = Find() ?? throw new KeyboardNotFoundException();
        try
        {
            HidStream stream = device.Open();
            stream.WriteTimeout = (int)ProtocolChannel.DefaultSendTimeout.TotalMilliseconds;
            return new Transport(device, stream, model);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new KeyboardException("Windows could not open the keyboard. Another program may be using it.", e);
        }
    }

    /// <summary>The first keyboard that the app knows. With two plugged in, it is the model that comes first in <see cref="KeyboardModel.All"/>.</summary>
    private static (HidDevice Device, KeyboardModel Model)? Find()
    {
        foreach (KeyboardModel model in KeyboardModel.All)
        {
            if (model.ProductIds.SelectMany(id => DeviceList.Local.GetHidDevices(KeyboardModel.VendorId, id)).FirstOrDefault(HasVendorUsage) is { } device)
            {
                return (device, model);
            }
        }

        return null;
    }

    private static bool HasVendorUsage(HidDevice device)
    {
        try
        {
            return device.GetReportDescriptor().DeviceItems.Any(item => item.Usages.ContainsValue(VendorUsage));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false; // Windows keeps some of the keyboard's other interfaces to itself.
        }
    }

    private sealed class Transport(HidDevice device, HidStream stream, KeyboardModel model) : IHidTransport
    {
        private const int ReportIdLength = 1;

        private readonly int _outputLength = device.GetMaxOutputReportLength();

        public string DeviceName { get; } = GetName(device, model);

        public KeyboardModel Model => model;

        public void Write(ReadOnlySpan<byte> request)
        {
            if (_outputLength != request.Length + ReportIdLength)
            {
                throw new KeyboardException($"The keyboard's report length is {_outputLength}, not the expected {request.Length + ReportIdLength}.");
            }

            byte[] report = new byte[_outputLength];
            request.CopyTo(report.AsSpan(ReportIdLength));
            stream.Write(report);
        }

        public byte[]? Read(TimeSpan timeout)
        {
            stream.ReadTimeout = Math.Max(1, (int)timeout.TotalMilliseconds);
            try
            {
                return stream.Read()[ReportIdLength..];
            }
            catch (TimeoutException)
            {
                return null;
            }
        }

        public void Dispose() => stream.Dispose();

        private static string GetName(HidDevice device, KeyboardModel model)
        {
            try
            {
                return device.GetProductName();
            }
            catch (IOException)
            {
                return model.Name;
            }
        }
    }
}
