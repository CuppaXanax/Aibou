namespace Aibou.Rendering;

/// <summary>Chooses which physical sensor dimension remains fixed when fitting a lens to an output gate.</summary>
public enum PhysicalSensorFit
{
    /// <summary>Keep sensor height fixed and adapt the gate width to the output aspect ratio.</summary>
    Vertical,
    /// <summary>Keep sensor width fixed and adapt the gate height to the output aspect ratio.</summary>
    Horizontal
}
