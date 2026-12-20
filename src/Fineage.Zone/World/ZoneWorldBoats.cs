using Fineage.Net.Contract;
using Fineage.Zone.Boats;
using Fineage.Zone.Spawns;

namespace Fineage.Zone.World;

/// <summary>Mobius <c>BoatManager</c> + vehicle scripts: boats move on schedules; passengers/boarding use vehicle packets later.</summary>
public sealed partial class ZoneWorld
{
    readonly bool _allowAmbientBoats;
    readonly Lazy<BoatCatalog> _boatCatalog = new(BoatCatalog.LoadDefault);
    readonly Dictionary<int, BoatRuntime> _boatRuntime = [];

    /// <summary>Mobius <c>BoatManager.getNewBoat</c> sets <c>baseHpMax</c> to 50 000 for every boat.</summary>
    const int BoatHp = 50_000;

    internal BoatCatalog BoatCatalog => _boatCatalog.Value;

    void BootstrapBoats()
    {
        if (!_allowAmbientBoats || !BoatSettings.Enabled || BoatCatalog.Count == 0)
            return;
        foreach (var def in BoatCatalog.All)
        {
            if (_boatRuntime.ContainsKey(def.Id))
                continue;
            int objectId = AllocateQuestNpcObjectId();
            // Mobius BoatManager.getNewBoat: a boat is not from data/npcs.json either — it is a synthesized
            // CreatureTemplate. Those are its numbers verbatim (baseHpMax 50 000, pDef/mDef 100, acc/eva/crit 38,
            // pAtk 0, mp 0, 3e-3 regen); run/walk speeds stay Fineage's vehicle movement speeds. Vehicle does not opt
            // out of lethalability, so Creature's default `true` is what the row carries here (no template row).
            var pawn = new SpawnNpcDefinition(objectId, def.BoatNpcId, $"boat_{def.Id}", def.SpawnX, def.SpawnY,
                def.SpawnZ, def.SpawnHeading, Attackable: false, MaxHp: BoatHp, RunSpeed: 800f, WalkSpeed: 400f,
                RespawnDelaySeconds: 0, RespawnRandomSeconds: 0, Title: "", NpcType: "Boat",
                PAtk: 0, PDef: 100, AttackSpeed: 0, Accuracy: 38, Evasion: 38, Critical: 38,
                MAtk: 0, MDef: 100, HpRegen: 0.003, MpRegen: 0.003, MaxMp: 0, Lethalable: true);
            var entity = BuildNpcPawn(pawn);
            entity.Running = true;
            entity.IsBoat = true;
            entity.BoatDefinitionId = def.Id;
            entity.HomeSet = false;
            RegisterNpcPawn(entity);
            _boatRuntime[def.Id] = new BoatRuntime
            {
                ObjectId = objectId,
                LegIndex = 0,
                PointIndex = 0,
                DockIndex = 0,
                Phase = BoatPhase.Leg
            };
            FanoutNewNpc(entity);
            BroadcastBoatMoveCore(entity, entity.X, entity.Y, entity.Z);
            ZoneLog.Info($"[boat] spawned id={def.Id} obj={objectId} at {def.SpawnX},{def.SpawnY}");
        }
    }

    internal IEnumerable<ZoneEntity> Boats() => _byId.Values.Where(e => e.IsBoat);

    internal void BroadcastBoatMove(ZoneEntity boat, int destX, int destY, int destZ)
    {
        using (_affinity.Step())
            BroadcastBoatMoveCore(boat, destX, destY, destZ);
    }

    void TickBoats(long now)
    {
        if (!_allowAmbientBoats || !BoatSettings.Enabled)
            return;
        foreach (var (_, rt) in _boatRuntime)
        {
            if (!_byId.TryGetValue(rt.ObjectId, out var boat) || !boat.IsBoat || boat.MoveActive)
                continue;
            if (rt.WaitUntilMs > now)
                continue;
            if (BoatCatalog.Get(boat.BoatDefinitionId) is not { } def)
                continue;

            switch (rt.Phase)
            {
                case BoatPhase.DockWait:
                    rt.Phase = BoatPhase.Leg;
                    rt.PointIndex = 0;
                    break;
                case BoatPhase.Leg:
                    if (def.Legs.Length == 0)
                        continue;
                    var leg = def.Legs[rt.LegIndex % def.Legs.Length];
                    if (leg.Points.Length == 0)
                    {
                        rt.LegIndex++;
                        continue;
                    }
                    if (rt.PointIndex >= leg.Points.Length)
                    {
                        rt.LegIndex = (rt.LegIndex + 1) % def.Legs.Length;
                        rt.PointIndex = 0;
                        if (def.Docks.Length > 0)
                        {
                            rt.Phase = BoatPhase.DockWait;
                            var dock = def.Docks[rt.DockIndex % def.Docks.Length];
                            rt.DockIndex++;
                            rt.WaitUntilMs = now + Math.Max(1000, dock.WaitMs);
                            if (dock.Points.Length > 0)
                            {
                                var pt = dock.Points[0];
                                boat.Heading = pt.Heading;
                                StartNpcMove(boat, pt.X, pt.Y, pt.Z, now);
                            }
                        }
                        continue;
                    }

                    var point = leg.Points[rt.PointIndex];
                    boat.RunSpeed = point.Speed;
                    boat.WalkSpeed = point.Speed / 2;
                    boat.Running = true;
                    boat.Heading = point.Heading;
                    StartNpcMove(boat, point.X, point.Y, point.Z, now);
                    rt.PointIndex++;
                    break;
            }
        }
    }

    void BroadcastBoatMoveCore(ZoneEntity boat, int destX, int destY, int destZ)
    {
        var watchers = NetWatchersOfPeers(boat);
        if (watchers is not { Count: > 0 } || NetBridge == null)
            return;
        if (!boat.MoveActive && boat.X == destX && boat.Y == destY && boat.Z == destZ)
        {
            NetBridge.FanoutVehicleInfo(watchers, VehicleInfoFrame(boat));
            return;
        }

        NetBridge.FanoutVehicleDeparture(watchers, VehicleDepartureFrame(boat, destX, destY, destZ));
    }

    static VehicleInfoNetMsg VehicleInfoFrame(ZoneEntity boat) => new()
    {
        BoatObjectId = boat.ObjectId,
        X = boat.X,
        Y = boat.Y,
        Z = boat.Z,
        Heading = boat.Heading
    };

    static VehicleDepartureNetMsg VehicleDepartureFrame(ZoneEntity boat, int destX, int destY, int destZ) => new()
    {
        BoatObjectId = boat.ObjectId,
        MoveSpeed = (int)(boat.Running ? boat.RunSpeed : boat.WalkSpeed),
        RotationSpeed = DefaultBoatRotationSpeed,
        DestX = destX,
        DestY = destY,
        DestZ = destZ
    };

    /// <summary>Mobius <c>VehiclePathPoint</c> default rotation when the datapack omits it.</summary>
    internal const int DefaultBoatRotationSpeed = 4000;
}

enum BoatPhase : byte
{
    Leg,
    DockWait
}

sealed class BoatRuntime
{
    public int ObjectId;
    public BoatPhase Phase;
    public int LegIndex;
    public int PointIndex;
    public int DockIndex;
    public long WaitUntilMs;
}