using Aibou.Platform;

namespace Aibou.Platform.Linux;

internal static class LinuxAtSpiProtocol
{
    internal static uint GetRole(PlatformAccessibilityRole role) => role switch
    {
        PlatformAccessibilityRole.Panel => 39,
        PlatformAccessibilityRole.Text => 60,
        PlatformAccessibilityRole.Button => 43,
        PlatformAccessibilityRole.Slider => 51,
        PlatformAccessibilityRole.Heading => 83,
        PlatformAccessibilityRole.Link => 88,
        PlatformAccessibilityRole.LiveRegion => 99,
        PlatformAccessibilityRole.TextBox => 79,
        _ => 66
    };

    internal static (uint Low, uint High) GetStateWords(
        PlatformAccessibilityState states,
        PlatformAccessibilityAction actions,
        PlatformAccessibilityRole role)
    {
        uint low = (1u << 25) | (1u << 30);
        uint high = 0;
        bool disabled = (states & PlatformAccessibilityState.Disabled) != 0;
        if (!disabled)
        {
            low |= (1u << 8) | (1u << 24);
        }
        if ((actions & PlatformAccessibilityAction.Focus) != 0)
        {
            low |= 1u << 11;
        }
        if ((states & PlatformAccessibilityState.Focused) != 0)
        {
            low |= 1u << 12;
        }
        if ((states & PlatformAccessibilityState.Checked) != 0)
        {
            low |= 1u << 4;
        }
        if ((states & PlatformAccessibilityState.Collapsed) != 0)
        {
            low |= 1u << 5;
        }
        if ((states & PlatformAccessibilityState.Expanded) != 0)
        {
            low |= 1u << 10;
        }
        if ((states & PlatformAccessibilityState.Pressed) != 0)
        {
            low |= 1u << 20;
        }
        if ((states & PlatformAccessibilityState.Selected) != 0)
        {
            low |= 1u << 23;
        }
        if ((states & PlatformAccessibilityState.Busy) != 0)
        {
            low |= 1u << 3;
        }
        if (role == PlatformAccessibilityRole.TextBox)
        {
            high |= 1u << 6;
            if ((states & PlatformAccessibilityState.ReadOnly) == 0)
            {
                low |= 1u << 7;
            }
        }
        if ((states & PlatformAccessibilityState.Required) != 0)
        {
            high |= 1u << 1;
        }
        if ((states & PlatformAccessibilityState.Invalid) != 0)
        {
            high |= 1u << 4;
        }
        if ((states & PlatformAccessibilityState.ReadOnly) != 0)
        {
            high |= 1u << 11;
        }
        return (low, high);
    }
}
