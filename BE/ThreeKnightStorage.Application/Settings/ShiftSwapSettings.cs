using ThreeKnightStorage.Domain.Constants;

namespace ThreeKnightStorage.Application.Settings;

public class ShiftSwapSettings
{
    public const string SectionName = "ShiftSwapSettings";

    public int CutoffHours { get; set; } = ShiftSwapConstants.DefaultCutoffHours;
}
