using BaseLib.Abstracts;
using BaseLib.Utils;
using ThermalVortex.ThermalVortexCode.Character;
using ThermalVortex.ThermalVortexCode.Extensions;

namespace ThermalVortex.ThermalVortexCode.Potions;

[Pool(typeof(ThermalVortexPotionPool))]
public abstract class ThermalVortexPotion : CustomPotionModel
{
    protected virtual string PotionIconStem => "placeholder";

    public override string CustomPackedImagePath => $"potions/{PotionIconStem}.png".ImagePath();
    public override string CustomPackedOutlinePath => $"potions/{PotionIconStem}_outline.png".ImagePath();
    public override string CustomLargeImagePath => $"potions/{PotionIconStem}_large.png".ImagePath();
}
