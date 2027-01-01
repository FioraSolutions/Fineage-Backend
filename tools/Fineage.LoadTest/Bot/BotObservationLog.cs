using System.Collections.Concurrent;
using System.Diagnostics;
using Fineage.Net.Contract;
using Fineage.Protocol;

namespace Fineage.LoadTest.Bot;

public readonly record struct ObservedFrame(
    DateTimeOffset At,
    ushort Opcode,
    byte[] Payload);

/// <summary>Thread-safe log of every zone frame a bot received (fanout + private).</summary>
public sealed class BotObservationLog
{
    const int MaxAttackRange = 1200;

    readonly ConcurrentQueue<ObservedFrame> _frames = new();
    readonly object _stateGate = new();
    readonly BotBagTracker? _bag;
    EntityTracker _tracker = new();
    TradeAskNetMsg? _lastTradeAsk;
    PrivateStoreListSellNetMsg? _lastPrivateStoreListSell;
    int _frameCount;

    public IReadOnlyList<ObservedFrame> Snapshot() => _frames.ToArray();
    public int FrameCount => Volatile.Read(ref _frameCount);
    public TradeAskNetMsg? LastTradeAsk => _lastTradeAsk;
    public PrivateStoreListSellNetMsg? LastPrivateStoreListSell => _lastPrivateStoreListSell;

    public bool ContainsOpcodeAfter(int afterFrame, params ushort[] opcodes)
    {
        int i = 0;
        foreach (var frame in _frames)
        {
            if (++i <= afterFrame)
                continue;
            foreach (ushort opcode in opcodes)
            {
                if (frame.Opcode == opcode)
                    return true;
            }
        }

        return false;
    }

    public bool ContainsSelfMagicSkillUseAfter(int afterFrame, int skillId)
    {
        int i = 0;
        lock (_stateGate)
        {
            ulong self = _tracker.SelfEntityValue;
            if (self == 0)
                return false;
            foreach (var frame in _frames)
            {
                if (++i <= afterFrame)
                    continue;
                if (frame.Opcode != NetOpcode.MagicSkillUse)
                    continue;
                var cast = NetCodec.DecodeMagicSkillUse(frame.Payload);
                if (cast.SkillId == skillId && (ulong)(uint)cast.CasterObjectId == self)
                    return true;
            }
        }

        return false;
    }

    public bool ContainsRejectAfter(int afterFrame, out string? code)
    {
        code = null;
        int i = 0;
        foreach (var frame in _frames)
        {
            if (++i <= afterFrame)
                continue;
            if (frame.Opcode != NetOpcode.Reject)
                continue;
            code = NetCodec.DecodeReject(frame.Payload).Code;
            return true;
        }

        return false;
    }

    public int? TryPickNearestGroundItem(int selfObjectId, int maxRange)
    {
        lock (_stateGate)
        {
            if (!_tracker.Entities.TryGetValue(_tracker.SelfEntityValue, out var self))
                return null;
            int best = 0;
            int bestDist = int.MaxValue;
            foreach (var ent in _tracker.Entities.Values)
            {
                if (ent.Despawned || ent.Kind != EntityKindNet.Item)
                    continue;
                int dist = Distance(self.X, self.Y, ent.X, ent.Y);
                if (dist > maxRange || dist >= bestDist)
                    continue;
                bestDist = dist;
                best = ent.ObjectId;
            }

            return best > 0 ? best : null;
        }
    }

    public List<int> ListGroundItemsInRange(int maxRange)
    {
        lock (_stateGate)
        {
            if (!_tracker.Entities.TryGetValue(_tracker.SelfEntityValue, out var self))
                return [];
            var found = new List<(int ObjectId, int Dist)>();
            foreach (var ent in _tracker.Entities.Values)
            {
                if (ent.Despawned || ent.Kind != EntityKindNet.Item)
                    continue;
                int dist = Distance(self.X, self.Y, ent.X, ent.Y);
                if (dist > maxRange)
                    continue;
                found.Add((ent.ObjectId, dist));
            }

            found.Sort(static (a, b) => a.Dist.CompareTo(b.Dist));
            return found.ConvertAll(static f => f.ObjectId);
        }
    }

    public bool TryGetGroundItemPosition(int groundObjectId, out int x, out int y, out int z)
    {
        lock (_stateGate)
        {
            if (_tracker.Entities.TryGetValue((ulong)groundObjectId, out var ent)
                && !ent.Despawned
                && ent.Kind == EntityKindNet.Item)
            {
                x = ent.X;
                y = ent.Y;
                z = ent.Z;
                return true;
            }
        }

        x = y = z = 0;
        return false;
    }

    static int Distance(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }

    public EntityTracker Tracker
    {
        get
        {
            lock (_stateGate)
                return _tracker.Clone();
        }
    }

    public void Record(ushort opcode, byte[] payload, DateTimeOffset at)
    {
        var copy = payload.ToArray();
        _frames.Enqueue(new ObservedFrame(at, opcode, copy));
        Interlocked.Increment(ref _frameCount);
        lock (_stateGate)
        {
            _tracker.Apply(opcode, copy, at);
            switch (opcode)
            {
                case NetOpcode.ItemList:
                    _bag?.ApplyItemList(NetCodec.DecodeItemList(copy));
                    break;
                case NetOpcode.InventoryUpdate:
                    _bag?.ApplyInventoryUpdate(NetCodec.DecodeInventoryUpdate(copy));
                    break;
                case NetOpcode.TradeAsk:
                    _lastTradeAsk = NetCodec.DecodeTradeAsk(copy);
                    break;
                case NetOpcode.PrivateStoreListSell:
                    _lastPrivateStoreListSell = NetCodec.DecodePrivateStoreListSell(copy);
                    break;
            }
        }
    }

    public void RecordCommandSent(ushort opcode, DateTimeOffset at, int targetObjectId = 0, int skillId = 0)
    {
        lock (_stateGate)
            _tracker.NoteLocalCommand(opcode, at, targetObjectId, skillId);
    }

    /// <summary>
    /// Local-only marker frame for a zone session boundary. It is never on the wire (server opcodes stop at the
    /// 0xFE00 extended block); recording it as a frame keeps the boundary in <see cref="Snapshot"/> so every replay
    /// of the log (trace builder, tests) sees the same lifecycle the live tracker saw.
    /// </summary>
    public const ushort SessionBoundaryOpcode = 0xFFFF;

    /// <summary>A new zone session (relog): every object seen on the previous connection is gone from view.</summary>
    public void BeginSession(DateTimeOffset at) => Record(SessionBoundaryOpcode, [], at);

    public void SetSelfEntity(ulong entityValue)
    {
        lock (_stateGate)
            _tracker.SetSelfEntity(entityValue);
    }

    public int VisibleNpcObjectId() => TryPickAttackTarget(out int target) ? target : 0;

    int _lastPickedTarget;
    public int LastPickedTargetDistance { get; private set; }

    /// <summary>True while a sent <paramref name="commandOpcode"/> still waits for its server response (TTL 3 s).</summary>
    public bool HasPendingCommand(ushort commandOpcode, DateTimeOffset now)
    {
        lock (_stateGate)
            return _tracker.HasPending(commandOpcode, now);
    }

    public bool IsSkillReady(int skillId, DateTimeOffset now)
    {
        lock (_stateGate)
            return _tracker.IsSkillReady(skillId, now);
    }

    /// <summary>True while <paramref name="objectId"/> is a visible, attackable NPC that has not been seen at 0 HP.</summary>
    public bool IsLiveAttackTarget(int objectId)
    {
        if (objectId <= 0)
            return false;
        lock (_stateGate)
        {
            foreach (var ent in _tracker.Entities.Values)
            {
                if (ent.ObjectId != objectId)
                    continue;
                return !ent.Despawned && ent.Attackable && ent.Kind == EntityKindNet.Npc && ent.Alive &&
                       (ent.MaxHp <= 0 || ent.CurHp > 0);
            }

            return false;
        }
    }

    public bool TryGetEntityPosition(int objectId, out int x, out int y, out int z)
    {
        lock (_stateGate)
        {
            foreach (var ent in _tracker.Entities.Values)
            {
                if (ent.ObjectId != objectId || ent.Despawned)
                    continue;
                x = ent.X;
                y = ent.Y;
                z = ent.Z;
                return true;
            }
        }

        x = y = z = 0;
        return false;
    }

    public bool TryPickInteractNpc(int? templateId, int maxRange, out int objectId, out int distance)
    {
        lock (_stateGate)
        {
            objectId = _tracker.PickInteractNpc(maxRange, out distance, templateId);
            return objectId != 0;
        }
    }

    public bool TryGetQuestCond(int questId, out int cond)
    {
        lock (_stateGate)
            return _tracker.TryGetQuestCond(questId, out cond);
    }

    public bool TryGetNpcHtml(int npcObjectId, out string html)
    {
        lock (_stateGate)
            return _tracker.TryGetNpcHtml(npcObjectId, out html!);
    }

    public int NpcHtmlRevision(int npcObjectId)
    {
        lock (_stateGate)
            return _tracker.NpcHtmlRevision(npcObjectId);
    }

    public bool TryPickAttackTarget(out int targetObjectId) =>
        TryPickAttackTarget(requiredTemplateId: null, out targetObjectId);

    public bool TryPickAttackTarget(int? requiredTemplateId, out int targetObjectId) =>
        TryPickAttackTarget(requiredTemplateId, MaxAttackRange, out targetObjectId);

    public bool TryPickAttackTarget(int? requiredTemplateId, int maxRange, out int targetObjectId) =>
        TryPickAttackTarget(requiredTemplateId, maxRange, excludedObjectIds: null, out targetObjectId);

    public bool TryPickAttackTarget(
        int? requiredTemplateId,
        int maxRange,
        IReadOnlySet<int>? excludedObjectIds,
        out int targetObjectId)
    {
        lock (_stateGate)
        {
            targetObjectId = _tracker.PickAttackableNpc(
                maxRange,
                out int dist,
                requiredTemplateId,
                allowedTemplateIds: null,
                excludedObjectIds);
            _lastPickedTarget = targetObjectId;
            LastPickedTargetDistance = dist;
            return targetObjectId > 0;
        }
    }

    public bool TryPickAttackTarget(IReadOnlySet<int> allowedTemplateIds, int maxRange, out int targetObjectId) =>
        TryPickAttackTarget(allowedTemplateIds, maxRange, excludedObjectIds: null, out targetObjectId);

    public bool TryPickAttackTarget(
        IReadOnlySet<int> allowedTemplateIds,
        int maxRange,
        IReadOnlySet<int>? excludedObjectIds,
        out int targetObjectId)
    {
        lock (_stateGate)
        {
            targetObjectId = _tracker.PickAttackableNpc(
                maxRange,
                out int dist,
                requiredTemplateId: null,
                allowedTemplateIds,
                excludedObjectIds);
            _lastPickedTarget = targetObjectId;
            LastPickedTargetDistance = dist;
            return targetObjectId > 0;
        }
    }

    public BotObservationLog(int botId, BotBagTracker? bag = null)
    {
        BotId = botId;
        _bag = bag;
    }

    /// <summary>Fleet index. Wire identity is the <c>IsSelf</c> spawn, not this id.</summary>
    public int BotId { get; }

    public sealed class EntityTracker
    {
        static readonly TimeSpan PendingTtl = TimeSpan.FromSeconds(3);

        readonly Dictionary<ulong, TrackedEntity> _byValue = new();
        long _spawnOrdinal;
        readonly List<PendingCommand> _pendingCombat = [];
        readonly List<double> _attackCommandToAttackStateMs = [];
        readonly List<double> _useSkillToMagicSkillUseMs = [];
        readonly List<LatencySample> _attackSamples = [];
        readonly List<LatencySample> _skillSamples = [];
        readonly List<LatencySample> _legacyCommandToFanoutSamples = [];
        readonly List<SpawnObservation> _spawnObservations = [];
        readonly List<QuestJournalEntryNet> _activeQuests = [];
        readonly Dictionary<int, string> _npcHtmlByObjectId = new();
        readonly Dictionary<int, int> _npcHtmlRevisionByObjectId = new();
        ulong _selfEntityValue;
        public ulong SelfEntityValue => _selfEntityValue;
        int _attackSampleCount;
        int _skillSampleCount;
        int _attackTimeoutCount;
        int _skillTimeoutCount;
        int _lastCommandTargetDistance;

        public int LastCommandTargetDistance => _lastCommandTargetDistance;
        public int AttackSampleCount => _attackSampleCount;
        readonly Dictionary<int, DateTimeOffset> _skillReadyAt = new();

        public bool HasPending(ushort commandOpcode, DateTimeOffset now)
        {
            ExpirePending(now);
            foreach (var p in _pendingCombat)
            {
                if (p.CommandOpcode == commandOpcode)
                    return true;
            }

            return false;
        }

        /// <summary>False until the reuse announced by this bot's last MagicSkillUse for <paramref name="skillId"/> has passed.</summary>
        public bool IsSkillReady(int skillId, DateTimeOffset now) =>
            !_skillReadyAt.TryGetValue(skillId, out var ready) || now >= ready;

        int _killsBySelf;
        int _deathsSeen;
        int _selfDeaths;
        readonly Dictionary<int, int> _knownSkills = new();
        int _selfCurMp;
        int _selfMaxMp;
        int _selfLevel = 1;
        long _selfExp;
        int _selfSp;
        bool _selfVitalsFromServer;
        readonly List<(DateTimeOffset At, string Code)> _rejectLog = [];
        readonly List<int> _selfAbnormalSkillIds = [];
        int _skillEffectsObserved;
        int _pendingSkillTarget;
        int _pendingSkillTargetHp;
        /// <summary>EntityDie frames naming this bot as the killer (real kills, not inferred from HP).</summary>
        public int KillsBySelf => _killsBySelf;
        /// <summary>EntityDie frames for any watched entity.</summary>
        public int DeathsSeen => _deathsSeen;
        /// <summary>EntityDie frames where the dead entity is this bot.</summary>
        public int SelfDeaths => _selfDeaths;
        public int SkillSampleCount => _skillSampleCount;
        public int AttackTimeoutCount => _attackTimeoutCount;
        public int SkillTimeoutCount => _skillTimeoutCount;
        public IReadOnlyDictionary<int, int> KnownSkills => _knownSkills;
        public int SelfCurMp => _selfCurMp;
        public int SelfMaxMp => _selfMaxMp;
        public int SelfLevel => _selfLevel;
        public long SelfExp => _selfExp;
        public int SelfSp => _selfSp;
        /// <summary>True after UserInfo or owner Exp/Sp StatusUpdate populated self vitals.</summary>
        public bool SelfVitalsFromServer => _selfVitalsFromServer;
        public IReadOnlyList<(DateTimeOffset At, string Code)> RejectLog => _rejectLog;
        public IReadOnlyList<int> SelfAbnormalSkillIds => _selfAbnormalSkillIds;
        public int SkillEffectsObserved => _skillEffectsObserved;

        public IReadOnlyDictionary<ulong, TrackedEntity> Entities => _byValue;

        /// <summary>Legacy aggregate; prefer <see cref="AttackFanoutSamples"/> and <see cref="SkillFanoutSamples"/>.</summary>
        public IReadOnlyList<LatencySample> CommandToFanoutSamples => _legacyCommandToFanoutSamples;

        public IReadOnlyList<LatencySample> AttackFanoutSamples => _attackSamples;
        public IReadOnlyList<LatencySample> SkillFanoutSamples => _skillSamples;
        /// <summary>
        /// Every EntitySpawn this bot received, in arrival order. The consistency oracle uses the timestamps to tell a
        /// CharInfo presence refresh (owner UserInfo in the same tick) from a lifecycle re-add; the raw open-run counter
        /// on <see cref="TrackedEntity"/> stays the protocol-blind count.
        /// </summary>
        public IReadOnlyList<SpawnObservation> SpawnObservations => _spawnObservations;

        public IReadOnlyList<QuestJournalEntryNet> ActiveQuests => _activeQuests;

        public bool TryGetNpcHtml(int npcObjectId, out string html) =>
            _npcHtmlByObjectId.TryGetValue(npcObjectId, out html!);

        public int NpcHtmlRevision(int npcObjectId) =>
            _npcHtmlRevisionByObjectId.GetValueOrDefault(npcObjectId);

        public bool TryGetQuestCond(int questId, out int cond)
        {
            foreach (var row in _activeQuests)
            {
                if (row.QuestId != questId)
                    continue;
                cond = row.Cond;
                return true;
            }

            cond = 0;
            return false;
        }

        public void SetSelfEntity(ulong entityValue) => _selfEntityValue = entityValue;

        /// <summary>
        /// A relog closes the zone connection and opens a new session whose knownlist starts empty: the server's
        /// enter-world sends every object in view again, exactly as the Interlude client sees after a restart
        /// (Mobius <c>RequestRestart</c> → <c>RestartResponse</c> wipes the client world; <c>EnterWorld</c> re-adds it).
        /// Every life seen on the old connection ends here. Without this the oracle counted one "duplicate spawn"
        /// per relog for every object in view (#1114: all 12,216 reconnect-storm issues were from relogging observers).
        /// Duplicates inside one session are still counted.
        /// </summary>
        public void BeginSession()
        {
            foreach (var key in _byValue.Keys.ToList())
            {
                var e = _byValue[key];
                if (e.Despawned && e.SpawnsWithoutDespawn == 0)
                    continue;
                _byValue[key] = e with
                {
                    Despawned = true,
                    SpawnsWithoutDespawn = 0,
                    IsMoveOrigin = false,
                    LastDespawnOrdinal = ++_spawnOrdinal
                };
            }

            _pendingCombat.Clear();
            _selfEntityValue = 0;
            _activeQuests.Clear();
            _npcHtmlByObjectId.Clear();
            _knownSkills.Clear();
            _rejectLog.Clear();
            _selfAbnormalSkillIds.Clear();
        }

        public EntityTracker Clone()
        {
            var t = new EntityTracker();
            foreach (var (k, v) in _byValue)
                t._byValue[k] = v with { };
            t._spawnOrdinal = _spawnOrdinal;
            t._attackCommandToAttackStateMs.AddRange(_attackCommandToAttackStateMs);
            t._useSkillToMagicSkillUseMs.AddRange(_useSkillToMagicSkillUseMs);
            t._attackSamples.AddRange(_attackSamples);
            t._skillSamples.AddRange(_skillSamples);
            t._legacyCommandToFanoutSamples.AddRange(_legacyCommandToFanoutSamples);
            t._selfEntityValue = _selfEntityValue;
            t._attackSampleCount = _attackSampleCount;
            t._skillSampleCount = _skillSampleCount;
            t._attackTimeoutCount = _attackTimeoutCount;
            t._skillTimeoutCount = _skillTimeoutCount;
            t._lastCommandTargetDistance = _lastCommandTargetDistance;
            t._killsBySelf = _killsBySelf;
            t._deathsSeen = _deathsSeen;
            t._selfDeaths = _selfDeaths;
            foreach (var (skill, ready) in _skillReadyAt)
                t._skillReadyAt[skill] = ready;
            t._spawnObservations.AddRange(_spawnObservations);
            t._activeQuests.AddRange(_activeQuests);
            foreach (var (oid, page) in _npcHtmlByObjectId)
                t._npcHtmlByObjectId[oid] = page;
            foreach (var (oid, rev) in _npcHtmlRevisionByObjectId)
                t._npcHtmlRevisionByObjectId[oid] = rev;
            foreach (var (id, lvl) in _knownSkills)
                t._knownSkills[id] = lvl;
            t._selfCurMp = _selfCurMp;
            t._selfMaxMp = _selfMaxMp;
            t._selfLevel = _selfLevel;
            t._selfExp = _selfExp;
            t._selfSp = _selfSp;
            t._selfVitalsFromServer = _selfVitalsFromServer;
            t._rejectLog.AddRange(_rejectLog);
            t._selfAbnormalSkillIds.AddRange(_selfAbnormalSkillIds);
            t._skillEffectsObserved = _skillEffectsObserved;
            return t;
        }

        public void Apply(ushort opcode, byte[] payload, DateTimeOffset at)
        {
            ExpirePending(at);
            switch (opcode)
            {
                case SessionBoundaryOpcode:
                    BeginSession();
                    break;
                case NetOpcode.SkillList:
                    {
                        var list = NetCodec.DecodeSkillList(payload);
                        _knownSkills.Clear();
                        foreach (var row in list.Skills ?? [])
                            _knownSkills[row.SkillId] = Math.Max(_knownSkills.GetValueOrDefault(row.SkillId), row.Level);
                        break;
                    }
                case NetOpcode.UserInfo:
                    {
                        var u = NetCodec.DecodeUserInfo(payload);
                        if (_selfEntityValue != 0 && u.EntityValue == _selfEntityValue)
                        {
                            _selfCurMp = u.CurMp;
                            _selfMaxMp = u.MaxMp;
                            _selfLevel = Math.Max(1, u.Level);
                            _selfExp = u.Exp;
                            _selfSp = u.Sp;
                            _selfVitalsFromServer = true;
                        }

                        break;
                    }
                case NetOpcode.Reject:
                    {
                        var reject = NetCodec.DecodeReject(payload);
                        _rejectLog.Add((at, reject.Code));
                        break;
                    }
                case NetOpcode.AbnormalStatusUpdate:
                    {
                        var ab = NetCodec.DecodeAbnormalStatusUpdate(payload);
                        if (_selfEntityValue != 0 && (ulong)(uint)ab.ObjectId == _selfEntityValue)
                        {
                            foreach (var eff in ab.Effects ?? [])
                            {
                                if (eff.Id > 0 && !_selfAbnormalSkillIds.Contains(eff.Id))
                                    _selfAbnormalSkillIds.Add(eff.Id);
                            }
                        }

                        break;
                    }
                case NetOpcode.QuestList:
                    {
                        var list = NetCodec.DecodeQuestList(payload);
                        _activeQuests.Clear();
                        if (list.Active is { Length: > 0 })
                            _activeQuests.AddRange(list.Active);
                        break;
                    }
                case NetOpcode.NpcHtml:
                    {
                        var page = NetCodec.DecodeNpcHtml(payload);
                        if (page.NpcObjectId > 0)
                        {
                            _npcHtmlByObjectId[page.NpcObjectId] = page.Html;
                            _npcHtmlRevisionByObjectId[page.NpcObjectId] =
                                _npcHtmlRevisionByObjectId.GetValueOrDefault(page.NpcObjectId) + 1;
                        }

                        break;
                    }
                case NetOpcode.DropItem:
                    {
                        var d = NetCodec.DecodeDropItem(payload);
                        ulong key = d.EntityValue;
                        _byValue[key] = new TrackedEntity
                        {
                            ObjectId = (int)key,
                            EntityGeneration = d.EntityGeneration,
                            Kind = EntityKindNet.Item,
                            X = d.X,
                            Y = d.Y,
                            Z = d.Z,
                            PositionUpdatedAt = at,
                            Despawned = false
                        };
                        break;
                    }
                case NetOpcode.GetItem:
                    {
                        var g = NetCodec.DecodeGetItem(payload);
                        foreach (var (key, ent) in _byValue.ToList())
                        {
                            if (ent.ObjectId != g.ItemObjectId)
                                continue;
                            _byValue[key] = ent with { Despawned = true };
                            break;
                        }

                        break;
                    }
                case NetOpcode.EntitySpawn:
                    {
                        var s = NetCodec.DecodeEntitySpawn(payload);
                        int oid = (int)s.EntityValue;
                        var previous = _byValue.GetValueOrDefault(s.EntityValue);
                        // A despawn closes the life. The next spawn starts a new open run.
                        // SpawnCount stays lifetime-cumulative; the oracle reads the open run,
                        // otherwise a respawn (gremlin decay + 15s) looks like a spawn with no despawn.
                        bool openedLife = previous == null || previous.Despawned || previous.SpawnsWithoutDespawn == 0;
                        int openRun = openedLife
                            ? 1
                            : previous!.SpawnsWithoutDespawn + 1;
                        _byValue[s.EntityValue] = new TrackedEntity
                        {
                            ObjectId = oid,
                            EntityGeneration = s.EntityGeneration,
                            Kind = s.Kind,
                            Name = s.Name,
                            TemplateId = s.TemplateId,
                            Attackable = s.Attackable,
                            Alive = !s.Dead,
                            X = s.X,
                            Y = s.Y,
                            Z = s.Z,
                            PositionUpdatedAt = at,
                            MaxHp = s.MaxHp,
                            CurHp = s.CurHp > 0 ? s.CurHp : s.MaxHp,
                            HpUpdatedAt = at,
                            ExpectedPeerHp = s.CurHp > 0 ? s.CurHp : s.MaxHp,
                            ExpectedPeerHpAt = at,
                            LastSpawnOrdinal = ++_spawnOrdinal,
                            LastDespawnOrdinal = previous?.LastDespawnOrdinal ?? 0,
                            LastDeathAt = previous?.LastDeathAt,
                            SpawnCount = (previous?.SpawnCount ?? 0) + 1,
                            SpawnsWithoutDespawn = openRun,
                            Despawned = false,
                            IsMoveOrigin = false
                        };
                        _spawnObservations.Add(new SpawnObservation(
                            s.EntityValue, oid, at, s.Kind, s.EntityGeneration, s.IsSelf, openedLife));
                        // The entering client's own pawn is the only spawn marked IsSelf.
                        // Target range and AttackState/MagicSkillUse pairing both key off this id.
                        if (s.IsSelf)
                            _selfEntityValue = s.EntityValue;
                        break;
                    }
                case NetOpcode.EntityDie:
                    {
                        var die = NetCodec.DecodeEntityDie(payload);
                        _deathsSeen++;
                        if (_selfEntityValue != 0 && die.EntityValue == _selfEntityValue)
                            _selfDeaths++;
                        if (_selfEntityValue != 0 && (ulong)(uint)die.KillerObjectId == _selfEntityValue)
                            _killsBySelf++;
                        if (_byValue.TryGetValue(die.EntityValue, out var dead))
                        {
                            // Death ends the current life even though the corpse remains known. Without closing
                            // the spawn run, a later respawn/CharInfo EntitySpawn looks like a duplicate spawn.
                            _byValue[die.EntityValue] = dead with
                            {
                                Alive = false,
                                CurHp = 0,
                                HpUpdatedAt = at,
                                ExpectedPeerHp = 0,
                                ExpectedPeerHpAt = at,
                                LastDeathAt = at,
                                SpawnsWithoutDespawn = 0,
                                IsMoveOrigin = false
                            };
                        }
                        break;
                    }
                case NetOpcode.EntityDespawn:
                    {
                        var d = NetCodec.DecodeEntityDespawn(payload);
                        if (_byValue.TryGetValue(d.EntityValue, out var e))
                        {
                            e.Despawned = true;
                            e.SpawnsWithoutDespawn = 0;
                            e.IsMoveOrigin = false;
                            e.LastDespawnOrdinal = ++_spawnOrdinal;
                            _byValue[d.EntityValue] = e;
                        }

                        break;
                    }
                case NetOpcode.MoveState:
                    {
                        var m = NetCodec.DecodeMoveState(payload);
                        ulong key = m.EntityValue;
                        // Origin is where the server says the pawn is when it emits the leg. Dest is only the
                        // requested endpoint and can be thousands of units away (re-targets, approach toggles);
                        // treating it as the current position invents pairs along a point never reached.
                        if (_byValue.TryGetValue(key, out var e))
                        {
                            e.X = m.OriginX;
                            e.Y = m.OriginY;
                            e.Z = m.OriginZ;
                            e.PositionUpdatedAt = at;
                            e.Despawned = false;
                            e.IsMoveOrigin = true;
                            _byValue[key] = e;
                        }
                        else
                        {
                            _byValue[key] = new TrackedEntity
                            {
                                ObjectId = (int)m.EntityValue,
                                EntityGeneration = m.EntityGeneration,
                                X = m.OriginX,
                                Y = m.OriginY,
                                Z = m.OriginZ,
                                PositionUpdatedAt = at,
                                IsMoveOrigin = true
                            };
                        }

                        break;
                    }
                case NetOpcode.PositionCorrection:
                    {
                        // Server-authoritative XYZ after a drift check: the client must treat this as the pawn.
                        var c = NetCodec.DecodePositionCorrection(payload);
                        ulong key = c.EntityValue;
                        if (_byValue.TryGetValue(key, out var e))
                        {
                            e.X = c.X;
                            e.Y = c.Y;
                            e.Z = c.Z;
                            e.PositionUpdatedAt = at;
                            e.Despawned = false;
                            e.IsMoveOrigin = false;
                            _byValue[key] = e;
                        }

                        break;
                    }
                case NetOpcode.TeleportToLocation:
                    {
                        // Gatekeeper/admin/scroll teleports snap the pawn; watchers and the owner both get this.
                        var t = NetCodec.DecodeTeleportToLocation(payload);
                        ulong key = (ulong)(uint)t.ObjectId;
                        if (_byValue.TryGetValue(key, out var e))
                        {
                            e.X = t.X;
                            e.Y = t.Y;
                            e.Z = t.Z;
                            e.PositionUpdatedAt = at;
                            e.IsMoveOrigin = false;
                            _byValue[key] = e;
                        }

                        break;
                    }
                case NetOpcode.StatusUpdate:
                    {
                        var st = NetCodec.DecodeStatusUpdate(payload);
                        ulong key = st.EntityValue;
                        if (_byValue.TryGetValue(key, out var e))
                        {
                            // Kill/level updates carry Level/Exp/Sp and are sent to the owner only (Mobius
                            // PlayerStat.addLevel -> updateUserInfo), so they must not become the HP state peers
                            // are expected to hold.
                            bool selfOnly = false;
                            bool sawHp = false;
                            for (int i = 0; i < st.AttributeIds.Length && i < st.Values.Length; i++)
                            {
                                switch (st.AttributeIds[i])
                                {
                                    case InterludeStatus.CurHp:
                                        e.CurHp = st.Values[i];
                                        sawHp = true;
                                        break;
                                    case InterludeStatus.MaxHp:
                                        e.MaxHp = st.Values[i];
                                        sawHp = true;
                                        break;
                                    case InterludeStatus.Level:
                                        _selfLevel = Math.Max(1, st.Values[i]);
                                        selfOnly = true;
                                        break;
                                    case InterludeStatus.CurMp:
                                        if (_selfEntityValue == key)
                                            _selfCurMp = st.Values[i];
                                        selfOnly = true;
                                        break;
                                    case InterludeStatus.MaxMp:
                                        if (_selfEntityValue == key)
                                            _selfMaxMp = st.Values[i];
                                        selfOnly = true;
                                        break;
                                    case InterludeStatus.Exp:
                                        if (_selfEntityValue == key)
                                        {
                                            _selfExp = st.Values[i];
                                            _selfVitalsFromServer = true;
                                        }

                                        selfOnly = true;
                                        break;
                                    case InterludeStatus.Sp:
                                        if (_selfEntityValue == key)
                                        {
                                            _selfSp = st.Values[i];
                                            _selfVitalsFromServer = true;
                                        }

                                        selfOnly = true;
                                        break;
                                }
                            }

                            if (sawHp)
                            {
                                e.HpUpdatedAt = at;
                                if (!selfOnly)
                                {
                                    e.ExpectedPeerHp = e.CurHp;
                                    e.ExpectedPeerHpAt = at;
                                }
                            }

                            _byValue[key] = e;
                        }

                        break;
                    }
                case NetOpcode.AttackState:
                    {
                        var a = NetCodec.DecodeAttackState(payload);
                        if (_selfEntityValue != 0 && a.AttackerValue == _selfEntityValue)
                        {
                            TryClosePending(NetOpcode.AttackState, at, p => p.CommandOpcode == NetOpcode.AttackRequest);
                        }

                        break;
                    }
                case NetOpcode.MagicSkillUse:
                    {
                        var c = NetCodec.DecodeMagicSkillUse(payload);
                        if (_selfEntityValue != 0 && (ulong)(uint)c.CasterObjectId == (ulong)(uint)_selfEntityValue)
                        {
                            // The server's own reuse for this cast: the fighter waits it out instead of drawing skill_reuse.
                            _skillReadyAt[c.SkillId] = at.AddMilliseconds(Math.Max(c.ReuseDelayMs, c.HitTimeMs));
                            TryClosePending(NetOpcode.MagicSkillUse, at,
                                p => p.CommandOpcode == NetOpcode.UseSkill && (p.SkillId == 0 || p.SkillId == c.SkillId));
                        }

                        if (_selfEntityValue != 0 && (ulong)(uint)c.CasterObjectId == (ulong)(uint)_selfEntityValue)
                            NoteTargetHpDropAfterCast(c.SkillId, at);

                        break;
                    }
                case NetOpcode.SocialAction:
                    {
                        var sa = NetCodec.DecodeSocialAction(payload);
                        if (_byValue.TryGetValue(sa.EntityValue, out var e))
                        {
                            e.LastSocialAction = sa.ActionId;
                            _byValue[sa.EntityValue] = e;
                        }

                        break;
                    }
            }
        }

        public void NoteLocalCommand(ushort opcode, DateTimeOffset at, int targetObjectId, int skillId)
        {
            ExpirePending(at);
            if (opcode == NetOpcode.AttackRequest)
            {
                _lastCommandTargetDistance = DistanceToTarget(targetObjectId);
                _pendingCombat.Add(new PendingCommand(
                    NetOpcode.AttackRequest,
                    NetOpcode.AttackState,
                    targetObjectId,
                    SkillId: 0,
                    Stopwatch.GetTimestamp(),
                    at));
            }
            else if (opcode == NetOpcode.UseSkill)
            {
                _lastCommandTargetDistance = DistanceToTarget(targetObjectId);
                _pendingSkillTarget = targetObjectId;
                _pendingSkillTargetHp = TryGetEntityCurHp(targetObjectId) ?? 0;
                _pendingCombat.Add(new PendingCommand(
                    NetOpcode.UseSkill,
                    NetOpcode.MagicSkillUse,
                    targetObjectId,
                    skillId,
                    Stopwatch.GetTimestamp(),
                    at));
            }
        }

        public bool TryGetEntityCurHp(int objectId, out int curHp)
        {
            curHp = 0;
            foreach (var ent in _byValue.Values)
            {
                if (ent.ObjectId != objectId || ent.Despawned)
                    continue;
                curHp = ent.CurHp;
                return true;
            }

            return false;
        }

        int? TryGetEntityCurHp(int objectId) =>
            TryGetEntityCurHp(objectId, out int hp) ? hp : null;

        void NoteTargetHpDropAfterCast(int skillId, DateTimeOffset at)
        {
            _ = skillId;
            _ = at;
            if (_pendingSkillTarget <= 0)
                return;
            if (TryGetEntityCurHp(_pendingSkillTarget, out int hp) && hp < _pendingSkillTargetHp && _pendingSkillTargetHp > 0)
                _skillEffectsObserved++;
        }

        int DistanceToTarget(int targetObjectId)
        {
            if (targetObjectId <= 0 || !_byValue.TryGetValue(_selfEntityValue, out var self))
                return -1;
            foreach (var ent in _byValue.Values)
            {
                if (ent.ObjectId != targetObjectId || ent.Despawned)
                    continue;
                return Distance(self.X, self.Y, ent.X, ent.Y);
            }

            return -1;
        }

        void TryClosePending(ushort responseOpcode, DateTimeOffset at, Func<PendingCommand, bool> match)
        {
            for (int i = _pendingCombat.Count - 1; i >= 0; i--)
            {
                var p = _pendingCombat[i];
                if (p.ExpectedResponseOpcode != responseOpcode || !match(p))
                    continue;
                double ms = (at - p.SentAt).TotalMilliseconds;
                RecordSample(p.CommandOpcode, ms, at);
                _pendingCombat.RemoveAt(i);
                return;
            }
        }

        void RecordSample(ushort commandOpcode, double ms, DateTimeOffset at)
        {
            var sample = new LatencySample(ms, at);
            _legacyCommandToFanoutSamples.Add(sample);
            if (commandOpcode == NetOpcode.AttackRequest)
            {
                _attackCommandToAttackStateMs.Add(ms);
                _attackSamples.Add(sample);
                _attackSampleCount++;
            }
            else if (commandOpcode == NetOpcode.UseSkill)
            {
                _useSkillToMagicSkillUseMs.Add(ms);
                _skillSamples.Add(sample);
                _skillSampleCount++;
            }
        }

        void ExpirePending(DateTimeOffset now)
        {
            for (int i = _pendingCombat.Count - 1; i >= 0; i--)
            {
                if (now - _pendingCombat[i].SentAt <= PendingTtl)
                    continue;
                if (_pendingCombat[i].CommandOpcode == NetOpcode.AttackRequest)
                    _attackTimeoutCount++;
                else if (_pendingCombat[i].CommandOpcode == NetOpcode.UseSkill)
                    _skillTimeoutCount++;
                _pendingCombat.RemoveAt(i);
            }
        }

        /// <summary>
        /// Nearest living attackable NPC within <paramref name="maxRange"/> of the observer.
        /// The observer is the entity whose spawn was marked <c>IsSelf</c>.
        /// </summary>
        public int PickAttackableNpc(
            int maxRange,
            out int distance,
            int? requiredTemplateId = null,
            IReadOnlySet<int>? allowedTemplateIds = null,
            IReadOnlySet<int>? excludedObjectIds = null)
        {
            distance = -1;
            if (_selfEntityValue == 0 || !_byValue.TryGetValue(_selfEntityValue, out var self))
                return 0;

            int bestId = 0;
            int bestDist = int.MaxValue;
            foreach (var ent in _byValue.Values)
            {
                if (ent.Despawned || !ent.Attackable || ent.Kind != EntityKindNet.Npc || !ent.Alive)
                    continue;
                if (excludedObjectIds is not null && excludedObjectIds.Contains(ent.ObjectId))
                    continue;
                if (requiredTemplateId is int tid && ent.TemplateId != tid)
                    continue;
                if (allowedTemplateIds is not null && !allowedTemplateIds.Contains(ent.TemplateId))
                    continue;
                int dist = Distance(self.X, self.Y, ent.X, ent.Y);
                if (dist > maxRange)
                    continue;
                if (dist < bestDist || (dist == bestDist && (bestId == 0 || ent.ObjectId < bestId)))
                {
                    bestDist = dist;
                    bestId = ent.ObjectId;
                }
            }

            if (bestId == 0)
                return 0;

            distance = bestDist;
            return bestId;
        }

        /// <summary>Nearest living NPC within talk range (attackable or not).</summary>
        public int PickInteractNpc(int maxRange, out int distance, int? requiredTemplateId = null)
        {
            distance = -1;
            if (_selfEntityValue == 0 || !_byValue.TryGetValue(_selfEntityValue, out var self))
                return 0;

            int bestId = 0;
            int bestDist = int.MaxValue;
            foreach (var ent in _byValue.Values)
            {
                if (ent.Despawned || ent.Kind != EntityKindNet.Npc || !ent.Alive)
                    continue;
                if (requiredTemplateId is int tid && ent.TemplateId != tid)
                    continue;
                int dist = Distance(self.X, self.Y, ent.X, ent.Y);
                if (dist > maxRange)
                    continue;
                if (dist < bestDist || (dist == bestDist && (bestId == 0 || ent.ObjectId < bestId)))
                {
                    bestDist = dist;
                    bestId = ent.ObjectId;
                }
            }

            if (bestId == 0)
                return 0;

            distance = bestDist;
            return bestId;
        }

        static int Distance(int x1, int y1, int x2, int y2)
        {
            long dx = x1 - x2;
            long dy = y1 - y2;
            return (int)Math.Sqrt(dx * dx + dy * dy);
        }

        readonly record struct PendingCommand(
            ushort CommandOpcode,
            ushort ExpectedResponseOpcode,
            int TargetObjectId,
            int SkillId,
            long SentAtMonotonicTicks,
            DateTimeOffset SentAt);

        /// <summary>
        /// One EntitySpawn frame as received. <see cref="OpenedLife"/> is true for the first spawn after no known
        /// entity, a despawn, or a death; all later observations in that run are candidate duplicates until one is
        /// classified as a CharInfo refresh by the oracle.
        /// </summary>
        public readonly record struct SpawnObservation(
            ulong EntityValue,
            int ObjectId,
            DateTimeOffset At,
            EntityKindNet Kind,
            uint EntityGeneration,
            bool IsSelf,
            bool OpenedLife);

        public readonly record struct LatencySample(double Milliseconds, DateTimeOffset ObservedAt);
    }

    public sealed record TrackedEntity
    {
        public int ObjectId { get; init; }
        public uint EntityGeneration { get; init; }
        public EntityKindNet Kind { get; init; }
        public string Name { get; init; } = "";
        public int TemplateId { get; init; }
        public bool Attackable { get; init; }
        public bool Alive { get; init; } = true;
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
        /// <summary>When the position last changed (spawn/move/teleport). The oracle uses it to reject a stale ground.</summary>
        public DateTimeOffset PositionUpdatedAt { get; set; }
        /// <summary>
        /// True when <see cref="PositionUpdatedAt"/> came from a MoveState origin. That origin is the start of a
        /// movement turn; a later origin is the next turn, not a continuous ground for this view.
        /// </summary>
        public bool IsMoveOrigin { get; set; }
        public int CurHp { get; set; }
        public int MaxHp { get; set; }
        /// <summary>When the last spawn/status/die frame for this entity carried HP.</summary>
        public DateTimeOffset HpUpdatedAt { get; set; }
        /// <summary>
        /// Latest HP the server was expected to fan out to peers for this entity. Owner-only kill/level updates
        /// update <see cref="CurHp"/> but leave this untouched, so a stale peer bar is not called a desync.
        /// </summary>
        public int ExpectedPeerHp { get; set; }
        public DateTimeOffset ExpectedPeerHpAt { get; set; }
        public bool Despawned { get; set; }
        public long LastSpawnOrdinal { get; set; }
        public long LastDespawnOrdinal { get; set; }
        /// <summary>When this entity last died. Position comparisons across this instant are cross-life.</summary>
        public DateTimeOffset? LastDeathAt { get; set; }
        /// <summary>Lifetime EntitySpawn count, including lives closed by EntityDespawn.</summary>
        public int SpawnCount { get; set; }
        /// <summary>EntitySpawns since the last EntityDespawn. 1 on the first spawn of a life.</summary>
        public int SpawnsWithoutDespawn { get; set; }
        public int LastSocialAction { get; set; }
    }
}