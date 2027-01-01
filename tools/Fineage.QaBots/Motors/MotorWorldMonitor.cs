using Fineage.LoadTest.Bot;
using Fineage.Net.Contract;
using Fineage.Protocol;

namespace Fineage.QaBots.Motors;

internal sealed class MotorWorldMonitor
{
    readonly BotObservationLog _log;
    int _lastProcessedFrame;
    bool _sitting;
    int _lastSelfHp = -1;
    readonly Queue<int> _incomingAttacks = new();
    readonly HashSet<int> _damagedTargets = [];

    public MotorWorldMonitor(BotObservationLog log) => _log = log;

    public bool IsSitting => _sitting;

    public void Refresh(BotObservationLog log, int afterFrame)
    {
        int i = 0;
        foreach (var frame in log.Snapshot())
        {
            if (++i <= Math.Max(_lastProcessedFrame, afterFrame))
                continue;
            ProcessFrame(frame);
        }

        _lastProcessedFrame = log.FrameCount;
        var snap = log.Tracker;
        if (snap.SelfEntityValue != 0 &&
            snap.Entities.TryGetValue(snap.SelfEntityValue, out var self) &&
            self.MaxHp > 0)
        {
            if (_lastSelfHp > 0 && self.CurHp > 0 && self.CurHp < _lastSelfHp - 1)
                _incomingAttacks.Enqueue(0);
            _lastSelfHp = self.CurHp;
        }
    }

    void ProcessFrame(ObservedFrame frame)
    {
        switch (frame.Opcode)
        {
            case NetOpcode.ChangeWaitType:
                {
                    var w = NetCodec.DecodeChangeWaitType(frame.Payload);
                    if (w.EntityValue == _log.Tracker.SelfEntityValue)
                        _sitting = w.WaitType == ActionProtocol.WaitSitting;
                    break;
                }
            case NetOpcode.AttackState:
                {
                    var a = NetCodec.DecodeAttackState(frame.Payload);
                    ulong self = _log.Tracker.SelfEntityValue;
                    if (self != 0 && a.TargetValue == self)
                        _incomingAttacks.Enqueue((int)a.AttackerValue);
                    if (a.AttackerValue == self)
                        _damagedTargets.Add((int)a.TargetValue);
                    break;
                }
        }
    }

    public bool TryTakeIncomingAttack(out int attackerObjectId)
    {
        if (_incomingAttacks.Count > 0)
        {
            attackerObjectId = _incomingAttacks.Dequeue();
            return true;
        }

        attackerObjectId = 0;
        return false;
    }

    public bool TryTakeSelfHpDrop()
    {
        if (_incomingAttacks.Count > 0)
        {
            _incomingAttacks.Dequeue();
            return true;
        }

        return false;
    }

    public bool SawDamageToTarget(int targetObjectId) => _damagedTargets.Contains(targetObjectId);
}