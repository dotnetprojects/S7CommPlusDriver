using Xunit;

namespace S7CommPlusDriver.Tests
{
    public sealed class DbMemberTests
    {
        private static PVartypeListElement Field(uint type, POffsetInfoType offset,
            ushort attributes = 0x8AC0, byte flags = 0) => new PVartypeListElement
        {
            Softdatatype = type,
            OffsetInfoType = offset,
            AttributeFlags = attributes,
            BitoffsetinfoFlags = flags
        };

        private static S7CommPlusDbMember? Resolve(uint db, uint root, string path, System.Func<uint, PObject> load)
            => S7CommPlusProtocolSession.ResolveDbMember(db, root, path,
                id => S7CommPlusProtocolSession.IndexDbFields(load(id)));

        [Fact]
        public void InstanceTypeRequiresSuccessfulRidRead()
        {
            var address = new ItemAddress(0x8A0E0002, Ids.DB_ValueActual) { LID = [1] };
            const uint type = 0x93000015;
            Assert.Equal(type, new S7CommPlusReadResult(address, new ValueRID(type), 0).RelationIdValue);
            Assert.Null(new S7CommPlusReadResult(address, new ValueRID(type), 1).RelationIdValue);
            Assert.Null(new S7CommPlusReadResult(address, type, 0).RelationIdValue);
        }

        [Fact]
        public void MissingGraphSystemTypeLeavesContactReadableAndStepUnknown()
        {
            var root = new PObject(0x93000015, 0, 0);
            root.AddTagDescription("Step", Field(17, new POffsetInfoType_Struct
                { OptimizedAddress = 860, RelationId = 0x0208008A }, 0xCAC0));
            root.AddTagDescription("Input", Field(40, new POffsetInfoType_Std { OptimizedAddress = 24 }, 0x8090));
            var index = S7CommPlusProtocolSession.IndexDbFields(root);
            S7CommPlusDbMember? Read(string path) => S7CommPlusProtocolSession.ResolveDbMember(
                0x8A0E0002, root.RelationId, path, id => id == root.RelationId ? index : null);
            Assert.Null(Read("Step.X"));
            Assert.Equal(192u, Read("Input")?.BitOffset);
        }

        [Theory]
        [InlineData(2u, "BYTE")]
        [InlineData(52u, "USINT")]
        public void OptimizedMatrixResolvesCompressedStatusBytes(uint datatype, string name)
        {
            var root = new PObject(1, 0, 0);
            var data = new PObject(2, 0, 0);
            root.AddTagDescription("RTData", Field(17, new POffsetInfoType_Struct
                { OptimizedAddress = 64, RelationId = 2 }, 0xCAC0));
            data.AddTagDescription("CauseActiveCompressed", Field(datatype, new POffsetInfoType_Array1Dim
                { OptimizedAddress = 2, ArrayElementCount = 8 }, 0x3A80));
            var member = Resolve(0x8A0E0001, 1, "RTData.CauseActiveCompressed[7]", id => id == 1 ? root : data);
            Assert.NotNull(member);
            Assert.Equal(name, member.DataType);
            Assert.Equal(584u, member.BitOffset);
            Assert.Equal(8, member.BitSize);
        }

        [Fact]
        public void OnlineFbMetadataUsesTheRootTypeAndPhysicalStorageWidth()
        {
            // Observed FB9 metadata, instantiated as DB12. E2's bit 1 is for classic storage only.
            var type = new PObject(0x93000009, 0, 0);
            type.AddTagDescription("E2", Field(40, new POffsetInfoType_Std { OptimizedAddress = 9 }, 0x8090, 0x10));
            type.AddTagDescription("AktuellerCode", Field(52, new POffsetInfoType_Std
                { OptimizedAddress = 44, NonoptimizedAddress = 24 }));
            var input = Resolve(0x8A0E000C, type.RelationId, "e2", _ => type);
            Assert.Equal(new S7CommPlusDbMember(12, 0x8A0E000C, 0x93000009, 40, "BOOL", true, false, 72, 8), input);
            var code = Resolve(0x8A0E000C, type.RelationId, "AktuellerCode", _ => type);
            Assert.Equal(new S7CommPlusDbMember(12, 0x8A0E000C, 0x93000009, 52, "USINT", true, false, 352, 8), code);
        }

        [Theory]
        [InlineData(false, 2248u)]
        [InlineData(true, 168u)]
        public void MultiInstanceFollowsEachSectionSeparately(bool retain, uint expected)
        {
            var outer = new PObject(0x93000005, 0, 0);
            var inner = new PObject(0x93000004, 0, 0);
            var leaf = new PObject(0x93000065, 0, 0);
            outer.AddTagDescription("Keller", Field(17, new POffsetInfoType_FbSfb
                { RelationId = inner.RelationId, VolatileSectionOffset = 8, RetainSectionOffset = 4 }, 0xFAC0));
            inner.AddTagDescription("Eingang", Field(17, new POffsetInfoType_FbSfb
                { RelationId = leaf.RelationId, VolatileSectionOffset = 264, RetainSectionOffset = 8 }, 0xFAC0));
            leaf.AddTagDescription("BWM", Field(40, new POffsetInfoType_Std { OptimizedAddress = 9 }, 0x8A90,
                retain ? (byte)0xB0 : (byte)0x30));
            var result = Resolve(0x8A0E0001, outer.RelationId, "Keller.Eingang.BWM",
                id => id == outer.RelationId ? outer : id == inner.RelationId ? inner : leaf);
            Assert.NotNull(result);
            Assert.Equal(expected, result.BitOffset);
            Assert.Equal(retain, result.Retain);
        }

        [Fact]
        public void QuotedStructArrayResolvesPackedBool()
        {
            var root = new PObject(1, 0, 0);
            var step = new PObject(2, 0, 0);
            root.AddTagDescription("Step.1", Field(17, new POffsetInfoType_Struct1Dim
                { OptimizedAddress = 16, ArrayLowerBounds = -1, ArrayElementCount = 3, OptimizedStructSize = 4, RelationId = 2 }));
            step.AddTagDescription("X", Field(1, new POffsetInfoType_Std { OptimizedAddress = 1 }, 0x1EA2, 1));
            var member = Resolve(0x8A0E0001, 1, "\"Step.1\"[1].X", id => id == 1 ? root : step);
            Assert.NotNull(member);
            Assert.Equal(202u, member.BitOffset);
            Assert.Equal(1, member.BitSize);
        }

        [Theory]
        [InlineData("Flags[1, 5]", 26u)]
        [InlineData("Flags[2, 3]", 32u)]
        [InlineData("Bits", 45u)]
        [InlineData("CauseActiveCompressed[-1]", 88u)]
        public void UsesDeclaredBoundsAndClassicBitOffsets(string path, uint expected)
        {
            var type = new PObject(1, 0, 0);
            type.AddTagDescription("Flags", Field(1, new POffsetInfoType_ArrayMDim
            {
                NonoptimizedAddress = 3, MdimArrayLowerBounds = new[] { 3, 1 },
                MdimArrayElementCount = new uint[] { 3, 2 }, ArrayElementCount = 6
            }, 0, 8));
            type.AddTagDescription("Bits", Field(1, new POffsetInfoType_Std { NonoptimizedAddress = 5 }, 0, 0x58));
            type.AddTagDescription("CauseActiveCompressed", Field(2, new POffsetInfoType_Array1Dim
                { NonoptimizedAddress = 10, ArrayLowerBounds = -2, ArrayElementCount = 2 }, 0, 8));
            var member = Resolve(0x8A0E0001, 1, path, _ => type);
            Assert.NotNull(member);
            Assert.False(member.Optimized);
            Assert.Equal(expected, member.BitOffset);
        }

        [Theory]
        [InlineData("A")]
        [InlineData("A[-1]")]
        [InlineData("A[3]")]
        [InlineData("A[1,1]")]
        [InlineData("A[1].")]
        [InlineData("A[1")]
        [InlineData("\"A[1]")]
        [InlineData("Unknown")]
        [InlineData("Duplicate")]
        [InlineData("Overflow")]
        [InlineData("Int")]
        public void InvalidMembersNeverReturnAGuessedOffset(string path)
        {
            var type = new PObject(1, 0, 0);
            type.AddTagDescription("A", Field(2, new POffsetInfoType_Array1Dim { ArrayElementCount = 3 }));
            type.AddTagDescription("Duplicate", Field(2, new POffsetInfoType_Std()));
            type.AddTagDescription("duplicate", Field(2, new POffsetInfoType_Std()));
            type.AddTagDescription("Overflow", Field(2, new POffsetInfoType_Std { OptimizedAddress = uint.MaxValue }));
            type.AddTagDescription("Int", Field(5, new POffsetInfoType_Std()));
            Assert.Null(Resolve(0x8A0E0001, 1, path, _ => type));
        }
    }
}
