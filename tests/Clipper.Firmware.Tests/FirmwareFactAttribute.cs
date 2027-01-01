namespace Clipper.Firmware.Tests;

/// <summary>A test that needs the Clipper's firmware. Skipped, with the reason, when it can't be downloaded.</summary>
public sealed class FirmwareFactAttribute : FactAttribute
{
    public FirmwareFactAttribute() => Skip = FirmwareFile.Clipper.Problem;
}

/// <inheritdoc cref="FirmwareFactAttribute"/>
public sealed class FirmwareTheoryAttribute : TheoryAttribute
{
    public FirmwareTheoryAttribute() => Skip = FirmwareFile.Clipper.Problem;
}

/// <summary>A test that needs the Vanguard's firmware. Skipped, with the reason, when it can't be downloaded.</summary>
public sealed class VanguardFactAttribute : FactAttribute
{
    public VanguardFactAttribute() => Skip = FirmwareFile.Vanguard.Problem;
}

/// <inheritdoc cref="VanguardFactAttribute"/>
public sealed class VanguardTheoryAttribute : TheoryAttribute
{
    public VanguardTheoryAttribute() => Skip = FirmwareFile.Vanguard.Problem;
}
