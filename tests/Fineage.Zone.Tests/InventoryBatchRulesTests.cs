using Fineage.Protocol;
using Fineage.Zone.Inventory;
using Fineage.Zone.Manor;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class InventoryBatchRulesTests
{
    [Fact]
    public void Duplicate_object_id_line_error()
    {
        Assert.Equal("bad_request", InventoryBatchRules.DuplicateObjectIdLineError(true, "bad_request"));
        Assert.Null(InventoryBatchRules.DuplicateObjectIdLineError(false, "bad_request"));
        Assert.Equal(PrivateStoreProtocol.Item, InventoryBatchRules.DuplicateObjectIdLineError(true, PrivateStoreProtocol.Item));
    }

    [Fact]
    public void Manor_crop_batch_duplicate_uses_bad_request()
    {
        Assert.Equal("bad_request", ManorRules.CropBatchDuplicateObjectIdError(true));
        Assert.Null(ManorRules.CropBatchDuplicateObjectIdError(false));
    }
}