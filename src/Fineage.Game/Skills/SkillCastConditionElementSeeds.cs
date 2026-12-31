namespace Fineage.Game.Skills;

/// <summary>
/// aCis <c>ConditionElementSeed</c> (pinned Interlude): fire/water/wind requirements, then
/// <c>seed_various</c> (one charge per distinct element) and <c>seed_any</c> (total remaining charges).
/// </summary>
public static class SkillCastConditionElementSeeds
{
    public static bool Met(int[] required, SkillCastConditionContext ctx)
    {
        if (required is not { Length: 5 })
            return false;

        int[] seeds =
        [
            ctx.ElementSeedPower(0),
            ctx.ElementSeedPower(1),
            ctx.ElementSeedPower(2)
        ];

        for (int i = 0; i < 3; i++)
        {
            if (seeds[i] >= required[i])
                seeds[i] -= required[i];
            else
                return false;
        }

        if (required[3] > 0)
        {
            int count = 0;
            for (int i = 0; i < seeds.Length && count < required[3]; i++)
            {
                if (seeds[i] > 0)
                {
                    seeds[i]--;
                    count++;
                }
            }

            if (count < required[3])
                return false;
        }

        if (required[4] > 0)
        {
            int count = 0;
            for (int i = 0; i < seeds.Length && count < required[4]; i++)
                count += seeds[i];
            if (count < required[4])
                return false;
        }

        return true;
    }
}