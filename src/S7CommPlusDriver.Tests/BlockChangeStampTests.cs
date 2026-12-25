using Xunit;

namespace S7CommPlusDriver.Tests;

public sealed class BlockChangeStampTests
{
    [Fact]
    public void CodeRequiresBothModificationTimesAndKeepsSubTickChanges()
    {
        var block = new PObject(10, Ids.FB_Class_Rid, 0);
        Assert.Null(S7CommPlusMetadataService.BlockChangeStamp(block));
        block.Attributes[Ids.Block_RuntimeModified] = new ValueTimestamp(1000);
        Assert.Null(S7CommPlusMetadataService.BlockChangeStamp(block));
        block.Attributes[Ids.FunctionalObject_ParameterModified] = new ValueTimestamp(3000);
        var original = S7CommPlusMetadataService.BlockChangeStamp(block);
        Assert.NotNull(original);
        block.Attributes[Ids.Block_RuntimeModified] = new ValueTimestamp(1001);
        Assert.NotEqual(original, S7CommPlusMetadataService.BlockChangeStamp(block));
        block.Attributes[Ids.Block_RuntimeModified] = new ValueTimestamp(1000);
        block.Attributes[Ids.FunctionalObject_ParameterModified] = new ValueTimestamp(3001);
        Assert.NotEqual(original, S7CommPlusMetadataService.BlockChangeStamp(block));
    }

    [Fact]
    public void DataBlockRequiresNonzeroRuntimeAndTracksSignatureChanges()
    {
        var block = new PObject(20, Ids.DB_Class_Rid, 0);
        block.Attributes[Ids.Block_RuntimeModified] = new ValueTimestamp(0);
        Assert.Null(S7CommPlusMetadataService.BlockChangeStamp(block));
        block.Attributes[Ids.Block_RuntimeModified] = new ValueTimestamp(10);
        var original = S7CommPlusMetadataService.BlockChangeStamp(block);
        Assert.NotNull(original);
        block.Attributes[Ids.Block_CRC] = new ValueUDInt(1);
        var changed = S7CommPlusMetadataService.BlockChangeStamp(block);
        Assert.NotEqual(original, changed);
        block.Attributes[Ids.Block_CRC] = new ValueUDInt(2);
        Assert.NotEqual(changed, S7CommPlusMetadataService.BlockChangeStamp(block));
    }
}
