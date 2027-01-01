namespace Fineage.Zone.Inventory;

/// <summary>
/// Pure guards for multi-line client inventory batches (warehouse withdraw/deposit, private store trades, manor crop turn-in).
/// </summary>
public static class InventoryBatchRules
{
    /// <param name="objectIdAlreadyInBatch">Pass <c>!seen.Add(objectId)</c>.</param>
    public static string? DuplicateObjectIdLineError(bool objectIdAlreadyInBatch, string errorCode) =>
        objectIdAlreadyInBatch ? errorCode : null;
}