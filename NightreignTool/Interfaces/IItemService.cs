using NightreignTool.Services;

namespace NightreignTool.Interfaces;

public interface IItemService
{
    string LastError { get; }
    int[] WeaponsInSlots();

    /// <summary>The weapon in a slot with what is on it; null: the slot is empty.</summary>
    HeldWeapon? Held(int slot);

    /// <summary>Gives the weapon in this slot another skill, other effects and spells; it stays the same weapon in the same place.</summary>
    bool Change(int slot, HeldWeapon to);
    bool GiveWeapon(WeaponOrder order, GiveMode mode, int slot = 0);
    bool GiveTalisman(int id, GiveMode mode, int slot = 0);
    bool GiveGoods(int id, int count, GiveMode mode);
    bool GiveKeep(int id);
}
