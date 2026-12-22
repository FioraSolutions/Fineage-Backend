using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Login.Net;
using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class CharSelectWeaponEnchantTests
{
    [Fact]
    public void LobbyRoster_row_weapon_enchant_from_equipped_RHand_and_zero_when_unarmed()
    {
        var store = MemoryAccountStore.InMemory();
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("ench", "passpass1234").Ok);
        var created = service.CreateHuman("ench", "Hero", HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        var ch = created.Value!;
        int cid = ch.Id;

        Assert.True(store.TryReplaceItems("ench", cid, default,
        [
            new StoredItem(2369, 1, (int)PaperdollSlot.RHand, EnchantLevel: 12),
            new StoredItem(1146, 1, (int)PaperdollSlot.Chest),
            new StoredItem(1147, 1, (int)PaperdollSlot.Legs),
        ]));

        ch = store.FindById("ench", cid)!;
        var now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var row = LobbyRoster.Row(ch, slot: 0, now, lastPlayedId: cid);
        Assert.Equal(12, row.WeaponEnchant);
        Assert.Equal(2369, row.WeaponItemId);

        var net = NetLoginServer.ToNet(row);
        Assert.Equal(12, net.WeaponEnchant);

        Assert.True(store.TryReplaceItems("ench", cid, default,
        [
            new StoredItem(1146, 1, (int)PaperdollSlot.Chest),
            new StoredItem(1147, 1, (int)PaperdollSlot.Legs),
        ]));
        ch = store.FindById("ench", cid)!;
        row = LobbyRoster.Row(ch, 0, now, cid);
        Assert.Equal(0, row.WeaponEnchant);
        Assert.Equal(0, row.WeaponItemId);
    }

    [Fact]
    public void CharacterRoster_codec_roundtrips_weapon_enchant_and_accepts_legacy_payload_without_tail()
    {
        var paperdoll = new int[CharSelectStats.PaperdollLength];
        paperdoll[(int)PaperdollSlot.RHand] = 6364;

        var msg = new CharacterRosterMsg
        {
            Characters =
            [
                new CharacterSummaryNet
                {
                    CharacterId = 101,
                    Slot = 0,
                    Name = "EnchantedHero",
                    WeaponItemId = 6364,
                    WeaponEnchant = 10,
                    Paperdoll = paperdoll
                },
                new CharacterSummaryNet
                {
                    CharacterId = 102,
                    Slot = 1,
                    Name = "PlainHero",
                    WeaponItemId = 6364,
                    WeaponEnchant = 0,
                    Paperdoll = paperdoll
                }
            ]
        };

        byte[] encoded = NetCodec.EncodeCharacterRoster(msg);
        var decoded = NetCodec.DecodeCharacterRoster(encoded);
        Assert.Equal(2, decoded.Characters.Length);
        Assert.Equal(10, decoded.Characters[0].WeaponEnchant);
        Assert.Equal(0, decoded.Characters[1].WeaponEnchant);

        int tailBytes = 2 + decoded.Characters.Length * 4;
        var legacy = encoded.AsSpan(0, encoded.Length - tailBytes);
        var legacyDecoded = NetCodec.DecodeCharacterRoster(legacy);
        Assert.Equal(2, legacyDecoded.Characters.Length);
        Assert.Equal(0, legacyDecoded.Characters[0].WeaponEnchant);
        Assert.Equal(0, legacyDecoded.Characters[1].WeaponEnchant);
    }

    [Fact]
    public void CreateResult_codec_roundtrips_weapon_enchant_and_accepts_legacy_summary_without_tail()
    {
        var paperdoll = new int[CharSelectStats.PaperdollLength];
        paperdoll[(int)PaperdollSlot.RHand] = 2369;

        var msg = new CreateResultMsg
        {
            Ok = true,
            Code = "ok",
            Message = "",
            Character = new CharacterSummaryNet
            {
                CharacterId = 1,
                Name = "Newbie",
                WeaponItemId = 2369,
                WeaponEnchant = 7,
                Paperdoll = paperdoll
            }
        };

        byte[] encoded = NetCodec.EncodeCreateResult(msg);
        var round = NetCodec.DecodeCreateResult(encoded);
        Assert.NotNull(round.Character);
        Assert.Equal(7, round.Character!.WeaponEnchant);

        int tailBytes = 4;
        var legacy = encoded.AsSpan(0, encoded.Length - tailBytes);
        var legacyDecoded = NetCodec.DecodeCreateResult(legacy);
        Assert.NotNull(legacyDecoded.Character);
        Assert.Equal(0, legacyDecoded.Character!.WeaponEnchant);
    }
}