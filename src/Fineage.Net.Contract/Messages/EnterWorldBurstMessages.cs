namespace Fineage.Net.Contract;

/// <summary>Mobius / aCis <c>ExStorageMaxCount</c> (wire <c>0xFE 0x2E</c>).</summary>
public sealed class ExStorageMaxCountNetMsg
{
    public int InventoryLimit { get; set; }
    public int WarehouseLimit { get; set; }
    public int FreightLimit { get; set; }
    public int PrivateSellLimit { get; set; }
    public int PrivateBuyLimit { get; set; }
    public int DwarfRecipeLimit { get; set; }
    public int CommonRecipeLimit { get; set; }
}

/// <summary>Mobius / aCis <c>PledgeSkillList</c> (wire <c>0xFE 0x39</c>): clan-owned skills only.</summary>
public sealed class PledgeSkillListNetMsg
{
    public PledgeSkillRowNet[] Skills { get; set; } = System.Array.Empty<PledgeSkillRowNet>();
}

public sealed class PledgeSkillRowNet
{
    public int SkillId { get; set; }
    public int Level { get; set; }
}