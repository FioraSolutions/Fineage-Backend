namespace Fineage.Game.Skills;

/// <summary>
/// One aCis <c>&lt;cond msgId="…" addName="…"&gt;</c> block. Blocks are evaluated in XML order;
/// the first failing block supplies the refusal system message.
/// </summary>
public sealed class SkillCastConditionBlock
{
    public const int DefaultMsgId = 113;

    public int MsgId { get; init; } = DefaultMsgId;

    /// <summary>aCis <c>addName</c> — when true, the refusal line includes the skill name (msg 113).</summary>
    public bool AddSkillName { get; init; }

    public required SkillCastCondition Condition { get; init; }
}