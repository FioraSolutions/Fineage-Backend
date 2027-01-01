namespace Fineage.Net.Contract;

public static partial class NetCodec
{
    public static byte[] EncodeExStorageMaxCount(ExStorageMaxCountNetMsg m) => Write(w =>
    {
        w.WriteInt32(m.InventoryLimit);
        w.WriteInt32(m.WarehouseLimit);
        w.WriteInt32(m.FreightLimit);
        w.WriteInt32(m.PrivateSellLimit);
        w.WriteInt32(m.PrivateBuyLimit);
        w.WriteInt32(m.DwarfRecipeLimit);
        w.WriteInt32(m.CommonRecipeLimit);
    });

    public static ExStorageMaxCountNetMsg DecodeExStorageMaxCount(ReadOnlySpan<byte> p)
    {
        var r = new Reader(p);
        return new ExStorageMaxCountNetMsg
        {
            InventoryLimit = r.ReadInt32(),
            WarehouseLimit = r.ReadInt32(),
            FreightLimit = r.ReadInt32(),
            PrivateSellLimit = r.ReadInt32(),
            PrivateBuyLimit = r.ReadInt32(),
            DwarfRecipeLimit = r.ReadInt32(),
            CommonRecipeLimit = r.ReadInt32()
        };
    }

    public static byte[] EncodePledgeSkillList(PledgeSkillListNetMsg m) => Write(w =>
    {
        var rows = m.Skills ?? System.Array.Empty<PledgeSkillRowNet>();
        w.WriteInt32(rows.Length);
        for (int i = 0; i < rows.Length; i++)
        {
            var row = rows[i] ?? new PledgeSkillRowNet();
            w.WriteInt32(row.SkillId);
            w.WriteInt32(row.Level);
        }
    });

    public static PledgeSkillListNetMsg DecodePledgeSkillList(ReadOnlySpan<byte> p)
    {
        var r = new Reader(p);
        int n = r.ReadInt32();
        if (n < 0)
            n = 0;
        var rows = new PledgeSkillRowNet[n];
        for (int i = 0; i < n; i++)
            rows[i] = new PledgeSkillRowNet { SkillId = r.ReadInt32(), Level = r.ReadInt32() };
        return new PledgeSkillListNetMsg { Skills = rows };
    }
}