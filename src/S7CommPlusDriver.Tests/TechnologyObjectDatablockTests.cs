using System.Collections.Generic;
using Xunit;

namespace S7CommPlusDriver.Tests;

/// <summary>
/// Technology object data blocks (e.g. TO_PositioningAxis) have their own class (0x11F8) but a RelationId in the
/// regular DB area 0x8a0e. They must be handled like data blocks so that browsing and symbol lookup find them.
/// </summary>
public class TechnologyObjectDatablockTests
{
    private static PObject Block(uint relationId, uint classId, string name)
    {
        var block = new PObject(relationId, classId, 0);
        block.AddAttribute(Ids.ObjectVariableTypeName, new ValueWString(name));
        return block;
    }

    [Fact]
    public void DatablockListContainsTechnologyObjectDatablocks()
    {
        var objects = new[]
        {
            Block(0x8a0e0006, Ids.DB_Class_Rid, "Data"),
            Block(0x8a0e0014, Ids.TechnologyObjectDB_Class_Rid, "PositioningAxis_1"),
            Block(0x8a120001, Ids.FB_Class_Rid, "Fb"),
        };
        var list = new List<S7CommPlusProtocolSession.DatablockInfo>();

        S7CommPlusProtocolSession.CollectDatablockInfos(objects, list);

        Assert.Equal(2, list.Count);
        var axis = Assert.Single(list, d => d.db_name == "PositioningAxis_1");
        Assert.Equal(0x8a0e0014u, axis.db_block_relid);
        Assert.Equal(20u, axis.db_number);
    }

    [Fact]
    public void NestedTechnologyObjectDatablocksAreCollected()
    {
        var program = new PObject(Ids.NativeObjects_thePLCProgram_Rid, Ids.PLCProgram_Class_Rid, 0);
        program.AddObject(Block(0x8a0e0014, Ids.TechnologyObjectDB_Class_Rid, "PositioningAxis_1"));
        var list = new List<S7CommPlusProtocolSession.DatablockInfo>();

        S7CommPlusProtocolSession.CollectDatablockInfos(new[] { program }, list);

        Assert.Equal("PositioningAxis_1", Assert.Single(list).db_name);
    }

    [Fact]
    public void TechnologyObjectDatablocksAreReportedAsDatablocks()
    {
        Assert.Equal(S7CommPlusBlockType.DB, S7CommPlusMetadataService.GetBlockTypeFromClassId(Ids.TechnologyObjectDB_Class_Rid));
    }
}
