using Fineage.Protocol;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class StatusUpdateMergeEquivalenceTests
{
    static readonly int[] VitalAttributes =
    [
        InterludeStatus.CurHp,
        InterludeStatus.MaxHp,
        InterludeStatus.CurMp,
        InterludeStatus.MaxMp,
        InterludeStatus.CurCp,
        InterludeStatus.MaxCp
    ];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(42)]
    public void Mailbox_coalesced_frames_match_sequential_client_state(int seed)
    {
        var random = new Random(1426 + seed);
        for (int step = 0; step < 300; step++)
        {
            StatusUpdateMsg[] frames = RandomFrames(random, random.Next(1, 8));
            var expected = new ClientVitalsState();
            foreach (StatusUpdateMsg frame in frames)
                expected.Apply(frame);

            var coalesced = CoalesceLikeMailbox(frames);
            var actual = new ClientVitalsState();
            foreach (StatusUpdateMsg frame in coalesced)
                actual.Apply(frame);

            Assert.True(expected.EqualsState(actual),
                $"seed={seed} step={step} original frames={frames.Length} coalesced={coalesced.Count}");
        }
    }

    static StatusUpdateMsg[] RandomFrames(Random random, int count)
    {
        var frames = new StatusUpdateMsg[count];
        for (int i = 0; i < count; i++)
        {
            int attributeCount = random.Next(1, 4);
            var ids = new int[attributeCount];
            var values = new int[attributeCount];
            for (int a = 0; a < attributeCount; a++)
            {
                ids[a] = VitalAttributes[random.Next(VitalAttributes.Length)];
                values[a] = random.Next(1, 200);
            }

            bool includesHp = ids.Contains(InterludeStatus.CurHp);
            frames[i] = new StatusUpdateMsg
            {
                ObjectId = 7,
                AttributeIds = ids,
                Values = values,
                HpIsSkillCost = includesHp && random.Next(2) == 0
            };
        }

        return frames;
    }

    static List<StatusUpdateMsg> CoalesceLikeMailbox(IReadOnlyList<StatusUpdateMsg> frames)
    {
        var emitted = new List<StatusUpdateMsg>();
        StatusUpdateMsg? open = null;
        foreach (StatusUpdateMsg frame in frames)
        {
            if (open is null)
            {
                open = frame;
                continue;
            }

            bool olderHasHp = StatusUpdateMerge.TryGetCurHp(open, out _);
            bool newerHasHp = StatusUpdateMerge.TryGetCurHp(frame, out _);
            if (newerHasHp && !olderHasHp)
            {
                emitted.Add(open);
                open = frame;
            }
            else if (StatusUpdateMerge.TryMerge(open, frame, authoritativeBeforeLatest: null, out StatusUpdateMsg merged))
                open = merged;
            else
            {
                emitted.Add(open);
                open = frame;
            }
        }

        if (open is not null)
            emitted.Add(open);
        return emitted;
    }

    sealed class ClientVitalsState
    {
        readonly Dictionary<int, int> _values = new();
        public bool? HpIsSkillCost { get; private set; }

        public void Apply(StatusUpdateMsg msg)
        {
            for (int i = 0; i < msg.AttributeIds.Length; i++)
                _values[msg.AttributeIds[i]] = msg.Values[i];
            if (StatusUpdateMerge.TryGetCurHp(msg, out _))
                HpIsSkillCost = msg.HpIsSkillCost;
        }

        public bool EqualsState(ClientVitalsState other)
        {
            if (HpIsSkillCost != other.HpIsSkillCost)
                return false;
            if (_values.Count != other._values.Count)
                return false;
            foreach (KeyValuePair<int, int> pair in _values)
            {
                if (!other._values.TryGetValue(pair.Key, out int value) || value != pair.Value)
                    return false;
            }

            return true;
        }
    }
}