namespace Clipper.Firmware.Tests;

/// <summary>A test that needs the keyboard's firmware. Skipped, with the reason, when it can't be downloaded.</summary>
public sealed class FirmwareFactAttribute : FactAttribute
{
    public FirmwareFactAttribute() => Skip = FirmwareFile.Problem;
}

/// <inheritdoc cref="FirmwareFactAttribute"/>
public sealed class FirmwareTheoryAttribute : TheoryAttribute
{
    public FirmwareTheoryAttribute() => Skip = FirmwareFile.Problem;
}
