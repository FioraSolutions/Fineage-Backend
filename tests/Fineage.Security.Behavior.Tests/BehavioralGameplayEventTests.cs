using Fineage.Security.Behavior;
using Xunit;

namespace Fineage.Security.Behavior.Tests;

public sealed class BehavioralGameplayEventTests
{
    [Fact]
    public void Create_rejects_invalid_character()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            BehavioralGameplayEvent.Create(1, 0, "a", BehavioralGameplayEventKind.MoveStart, 0, 0, 0));
    }

    [Fact]
    public void Create_rejects_oversized_account()
    {
        string longAccount = new string('a', BehavioralEventSchema.MaxAccountLength + 1);
        Assert.Throws<ArgumentException>(() =>
            BehavioralGameplayEvent.Create(1, 10, longAccount, BehavioralGameplayEventKind.MoveStart, 0, 0, 0));
    }
}