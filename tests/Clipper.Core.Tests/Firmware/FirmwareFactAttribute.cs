namespace Clipper.Core.Tests.Firmware;

/// <summary>A test that runs the keyboard's own firmware in an emulator. Skipped when it can't run.</summary>
public sealed class FirmwareFactAttribute : FactAttribute
{
    public FirmwareFactAttribute() => Skip = FirmwareKeyboard.WhyNot;
}

public sealed class FirmwareTheoryAttribute : TheoryAttribute
{
    public FirmwareTheoryAttribute() => Skip = FirmwareKeyboard.WhyNot;
}
