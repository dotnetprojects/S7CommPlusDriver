using S7CommPlusDriver.Internal;
using S7CommPlusDriver.ClientApi;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;
using OffsetInfoType = S7CommPlusDriver.POffsetInfoType.OffsetInfoType;

namespace S7CommPlusDriver.Tests
{
    public sealed class BrowserArrayTests
    {
        // gijzelaerr/s7commplus-python #310: S7-1500 V2.9 IEC_TIMER RU, IN, Q and standard DB bool5.
        [Theory]
        [InlineData("0c000000709d275f0180810014000c00", 0, 0)]
        [InlineData("0d000000bd0e31fc018a801114000c00", 1, 1)]
        [InlineData("0e0000002bb8a813018e812214000c00", 2, 2)]
        [InlineData("1c00000058369a4c018ac05d24002400", 5, 5)]
        [InlineData("0d000000bd0e31fc018a005314000c00", 3, 5)] // Distinct positions, classic flag clear.
        [InlineData("0d000000bd0e31fc011a820014000c00", 2, 2)] // Struct member.
        public void BoolPositionsFollowOffsetRecordLayout(string hex, int optimizedBit, int standardBit)
        {
            using var stream = new MemoryStream(Enumerable.Range(0, hex.Length / 2)
                .Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray());
            var field = new PVartypeListElement();
            field.Deserialize(stream);
            var type = new PObject(100, 0, 0);
            type.AddTagDescription("Flag", field);
            var browser = new Browser(false);
            browser.AddBlockNode(eNodeType.Root, "Data", 0x8A0E0001, type.RelationId);
            browser.SetTypeInfoContainerObjects(new List<PObject> { type });
            browser.BuildTree();
            browser.BuildFlatList();
            var variable = Assert.Single(browser.GetVarInfoList());
            Assert.Equal(optimizedBit, variable.OptBitoffset);
            Assert.Equal(standardBit, variable.NonOptBitoffset);

            var member = S7CommPlusProtocolSession.ResolveDbMember(0x8A0E0001, type.RelationId, "Flag",
                _ => S7CommPlusProtocolSession.IndexDbFields(type));
            var expected = field.GetAttributeFlagOptimizedAccess()
                ? variable.OptAddress * 8 + optimizedBit : variable.NonOptAddress * 8 + standardBit;
            Assert.Equal((uint)expected, member?.BitOffset);
        }

        [Theory]
        [InlineData(OffsetInfoType.Array1Dim, 5, 8, 5)]
        [InlineData(OffsetInfoType.StructElemArray1Dim, 8, 5, 5)]
        [InlineData(OffsetInfoType.ArrayMDim, 5, 8, 5)]
        [InlineData(OffsetInfoType.StructElemArrayMDim, 8, 5, 5)]
        [InlineData(OffsetInfoType.Array1Dim, 42, 0, 42)]
        [InlineData(OffsetInfoType.StructElemArray1Dim, 42, 0, 0)]
        public void StringArrayCapacityUsesTheOffsetRecordType(
            OffsetInfoType type, ushort first, ushort second, int expected)
        {
            Assert.Equal(expected, DecodeStringArrayOffset(type, first, second).MaxStringLength());
        }

        [Theory]
        [InlineData(OffsetInfoType.ArrayMDim, 50, 52)]
        [InlineData(OffsetInfoType.StructElemArrayMDim, 52, 50)]
        public void MultidimensionalStringMetadataProducesCorrectlySizedElementWrites(
            OffsetInfoType type, ushort first, ushort second)
        {
            var offsetInfo = DecodeStringArrayOffset(type, first, second);
            const uint stringType = Softdatatype.S7COMMP_SOFTDATATYPE_STRING;
            var browser = CreateBrowser(false, "Texts", stringType, offsetInfo);
            var variable = Assert.Single(browser.GetVarInfoList());
            Assert.Equal(50, variable.MaxStringLength);
            var tag = S7CommPlusProtocolSession.CreateResolvedPlcTag(variable);
            tag.SetValue(new[,] { { "a", "b", "c" }, { "d", "e", "f" } });
            tag.PrepareAggregateWrite();
            Assert.All(tag.AggregateElements, element =>
            {
                var bytes = Assert.IsType<ValueUSIntArray>(element.GetWriteValue()).GetValue();
                Assert.Equal(52, bytes.Length);
                Assert.Equal(50, bytes[0]);
            });

            var expanded = CreateBrowser(true, "Texts", stringType, offsetInfo).GetVarInfoList();
            Assert.Equal(new uint[] { 0, 52, 104, 156, 208, 260 }, expanded.Select(element => element.OptAddress));
        }

        [Fact]
        public void AggregatePrimitiveArrayReturnsOneItemWithBounds()
        {
            var browser = CreateBrowser(
                expandPrimitiveArrayElements: false,
                "Payload",
                Softdatatype.S7COMMP_SOFTDATATYPE_BYTE,
                new POffsetInfoType_Array1Dim
                {
                    ArrayLowerBounds = 5,
                    ArrayElementCount = 3,
                    OptimizedAddress = 100,
                    NonoptimizedAddress = 200,
                });

            var variable = Assert.Single(browser.GetVarInfoList());

            Assert.Equal("Data.Payload", variable.Name);
            Assert.Equal("8A0E0001.2A", variable.AccessSequence);
            Assert.Equal(Softdatatype.S7COMMP_SOFTDATATYPE_BYTE, variable.Softdatatype);
            Assert.Equal(100U, variable.OptAddress);
            Assert.Equal(200U, variable.NonOptAddress);
            Assert.Equal(3U, variable.ArrayElementCount);
            var dimension = Assert.Single(variable.ArrayDimensions);
            Assert.Equal(5, dimension.LowerBound);
            Assert.Equal(3U, dimension.ElementCount);
            Assert.Equal(7, dimension.UpperBound);
            Assert.True(variable.HmiVisible);
            Assert.True(variable.HmiAccessible);
            Assert.Equal(
                S7CommPlusSymbolCrc.ComputeArrayItemCrc("Payload", Softdatatype.S7COMMP_SOFTDATATYPE_BYTE, 5),
                variable.SymbolCrc);
        }

        [Fact]
        public void ExpandedPrimitiveArrayRetainsLegacyElementItems()
        {
            var browser = CreateBrowser(
                expandPrimitiveArrayElements: true,
                "Payload",
                Softdatatype.S7COMMP_SOFTDATATYPE_BYTE,
                new POffsetInfoType_Array1Dim
                {
                    ArrayLowerBounds = 5,
                    ArrayElementCount = 3,
                    OptimizedAddress = 100,
                    NonoptimizedAddress = 200,
                });

            var variables = browser.GetVarInfoList();

            Assert.Equal(new[] { "Data.Payload[5]", "Data.Payload[6]", "Data.Payload[7]" }, variables.Select(variable => variable.Name));
            Assert.Equal(new uint[] { 100, 101, 102 }, variables.Select(variable => variable.OptAddress));
            Assert.All(variables, variable =>
            {
                Assert.Equal(0U, variable.ArrayElementCount);
                Assert.Empty(variable.ArrayDimensions);
                Assert.Equal(0U, variable.SymbolCrc);
            });
        }

        [Theory]
        [InlineData(Softdatatype.S7COMMP_SOFTDATATYPE_BOOL)]
        [InlineData(Softdatatype.S7COMMP_SOFTDATATYPE_BBOOL)]
        public void ExpandedMultidimensionalBooleanArrayAlignsEveryRow(uint softdatatype)
        {
            var browser = CreateBrowser(
                expandPrimitiveArrayElements: true,
                "Flags",
                softdatatype,
                new POffsetInfoType_ArrayMDim
                {
                    ArrayElementCount = 6,
                    MdimArrayLowerBounds = new int[6],
                    MdimArrayElementCount = new uint[] { 3, 2, 0, 0, 0, 0 },
                });

            var variables = browser.GetVarInfoList();

            Assert.Equal("Data.Flags[1,0]", variables[3].Name);
            Assert.Equal(
                new[] { "8A0E0001.2A.0", "8A0E0001.2A.1", "8A0E0001.2A.2", "8A0E0001.2A.8", "8A0E0001.2A.9", "8A0E0001.2A.A" },
                variables.Select(variable => variable.AccessSequence));
        }

        [Fact]
        public void AggregateMultidimensionalArrayReportsSymbolOrderAndTotalCount()
        {
            var browser = CreateBrowser(
                expandPrimitiveArrayElements: false,
                "Matrix",
                Softdatatype.S7COMMP_SOFTDATATYPE_INT,
                new POffsetInfoType_ArrayMDim
                {
                    ArrayLowerBounds = 10,
                    ArrayElementCount = 6,
                    MdimArrayLowerBounds = new[] { 10, 20, 0, 0, 0, 0 },
                    MdimArrayElementCount = new uint[] { 3, 2, 0, 0, 0, 0 },
                });

            var variable = Assert.Single(browser.GetVarInfoList());

            Assert.Equal("Data.Matrix", variable.Name);
            Assert.Equal(6U, variable.ArrayElementCount);
            Assert.Collection(
                variable.ArrayDimensions,
                dimension =>
                {
                    Assert.Equal(20, dimension.LowerBound);
                    Assert.Equal(2U, dimension.ElementCount);
                },
                dimension =>
                {
                    Assert.Equal(10, dimension.LowerBound);
                    Assert.Equal(3U, dimension.ElementCount);
                });
        }

        [Fact]
        public void AggregateModeStillExpandsArraysOfStructures()
        {
            const uint rootTypeRelationId = 100;
            const uint elementTypeRelationId = 200;
            var rootType = CreateTypeObject(
                rootTypeRelationId,
                "Entries",
                Softdatatype.S7COMMP_SOFTDATATYPE_STRUCT,
                new POffsetInfoType_Struct1Dim
                {
                    ArrayLowerBounds = 1,
                    ArrayElementCount = 2,
                    RelationId = elementTypeRelationId,
                });
            var elementType = CreateTypeObject(
                elementTypeRelationId,
                "Value",
                Softdatatype.S7COMMP_SOFTDATATYPE_INT,
                new POffsetInfoType_Std());
            elementType.AddAttribute(Ids.TI_TComSize, new ValueUDInt(2));

            var browser = new Browser(expandPrimitiveArrayElements: false);
            browser.AddBlockNode(eNodeType.Root, "Data", 0x8A0E0001, rootTypeRelationId);
            browser.SetTypeInfoContainerObjects(new List<PObject> { rootType, elementType });
            browser.BuildTree();
            browser.BuildFlatList();

            var variables = browser.GetVarInfoList();
            Assert.Equal(new[] { "Data.Entries[1].Value", "Data.Entries[2].Value" }, variables.Select(variable => variable.Name));
            Assert.All(variables, variable =>
            {
                Assert.Equal(0U, variable.ArrayElementCount);
                Assert.Equal(0U, variable.SymbolCrc);
                Assert.True(variable.ContainsIndexedArray);
                Assert.Equal(0U, S7CommPlusProtocolSession.CreateResolvedPlcTag(variable).Address.SymbolCrc);
            });
        }

        [Fact]
        public void DtlArrayRemainsAnOpaqueAggregateDespiteItsTypeRelation()
        {
            const uint rootTypeRelationId = 100;
            const uint dtlTypeRelationId = 200;
            var rootType = CreateTypeObject(
                rootTypeRelationId,
                "Timestamps",
                Softdatatype.S7COMMP_SOFTDATATYPE_DTL,
                new POffsetInfoType_Struct1Dim
                {
                    ArrayLowerBounds = 1,
                    ArrayElementCount = 2,
                    RelationId = dtlTypeRelationId,
                });

            var browser = new Browser(expandPrimitiveArrayElements: false);
            browser.AddBlockNode(eNodeType.Root, "Data", 0x8A0E0001, rootTypeRelationId);
            browser.SetTypeInfoContainerObjects(new List<PObject> { rootType });
            browser.BuildTree();
            browser.BuildFlatList();

            var variable = Assert.Single(browser.GetVarInfoList());
            Assert.Equal("Data.Timestamps", variable.Name);
            Assert.Equal(Softdatatype.S7COMMP_SOFTDATATYPE_DTL, variable.Softdatatype);
            Assert.Equal(2U, variable.ArrayElementCount);
            Assert.Equal(1, Assert.Single(variable.ArrayDimensions).LowerBound);
            var tag = Assert.IsType<PlcTagDTLArray>(S7CommPlusProtocolSession.CreateResolvedPlcTag(variable));
            Assert.Equal(new[] { "8A0E0001.2A.0.1", "8A0E0001.2A.1.1" }, tag.AggregateElements.Select(element => element.Address.GetAccessString()));
        }

        [Fact]
        public void ExpandedDtlArrayReturnsAddressableDtlElementsInsteadOfInternalFields()
        {
            const uint rootTypeRelationId = 100;
            var rootType = CreateTypeObject(
                rootTypeRelationId,
                "Timestamps",
                Softdatatype.S7COMMP_SOFTDATATYPE_DTL,
                new POffsetInfoType_Struct1Dim
                {
                    ArrayLowerBounds = -1,
                    ArrayElementCount = 2,
                    RelationId = 200,
                });

            var browser = new Browser(expandPrimitiveArrayElements: true);
            browser.AddBlockNode(eNodeType.Root, "Data", 0x8A0E0001, rootTypeRelationId);
            browser.SetTypeInfoContainerObjects(new List<PObject> { rootType });
            browser.BuildTree();
            browser.BuildFlatList();

            Assert.Equal(
                new[] { "Data.Timestamps[-1]", "Data.Timestamps[0]" },
                browser.GetVarInfoList().Select(variable => variable.Name));
            Assert.All(browser.GetVarInfoList(), variable =>
            {
                Assert.Equal(Softdatatype.S7COMMP_SOFTDATATYPE_DTL, variable.Softdatatype);
                Assert.True(variable.ContainsIndexedArray);
                Assert.Equal(0U, variable.SymbolCrc);
                Assert.EndsWith(".1", variable.AccessSequence);
            });
        }

        /// <summary>
        /// Verifies that bulk tag creation does not attach a declaration CRC to a member selected through a multidimensional
        /// structure-array index, because S7-1500 PLCs reject that CRC and access-sequence combination.
        /// </summary>
        [Fact]
        public void MultidimensionalStructArrayBulkTagOmitsDeclarationCrc()
        {
            const uint rootTypeRelationId = 100;
            const uint elementTypeRelationId = 200;
            var rootType = CreateTypeObject(
                rootTypeRelationId,
                "Entries",
                Softdatatype.S7COMMP_SOFTDATATYPE_STRUCT,
                new POffsetInfoType_StructMDim
                {
                    ArrayLowerBounds = 1,
                    ArrayElementCount = 8,
                    MdimArrayLowerBounds = new[] { 1, 1, 1, 0, 0, 0 },
                    MdimArrayElementCount = new uint[] { 2, 2, 2, 0, 0, 0 },
                    RelationId = elementTypeRelationId,
                });
            var elementType = CreateTypeObject(
                elementTypeRelationId,
                "Compress",
                Softdatatype.S7COMMP_SOFTDATATYPE_BOOL,
                new POffsetInfoType_Std());
            elementType.AddAttribute(Ids.TI_TComSize, new ValueUDInt(1));

            var browser = new Browser(expandPrimitiveArrayElements: false);
            browser.AddBlockNode(eNodeType.Root, "Data", 0x8A0E0001, rootTypeRelationId);
            browser.SetTypeInfoContainerObjects(new List<PObject> { rootType, elementType });
            browser.BuildTree();
            browser.BuildFlatList();

            var variable = Assert.Single(
                browser.GetVarInfoList(),
                item => item.Name == "Data.Entries[2,1,1].Compress");
            var tag = S7CommPlusProtocolSession.CreateResolvedPlcTag(variable);

            Assert.True(variable.ContainsIndexedArray);
            Assert.Equal(0U, variable.SymbolCrc);
            Assert.NotNull(tag);
            Assert.Equal(0U, tag.Address.SymbolCrc);
        }

        [Fact]
        public void NestedLeafInheritsDisabledHmiFlagsFromContainingMember()
        {
            const uint rootTypeRelationId = 100;
            const uint nestedTypeRelationId = 200;
            var rootType = CreateTypeObject(
                rootTypeRelationId,
                "State",
                Softdatatype.S7COMMP_SOFTDATATYPE_STRUCT,
                new POffsetInfoType_Struct { RelationId = nestedTypeRelationId },
                attributeFlags: 0x0000);
            var nestedType = CreateTypeObject(
                nestedTypeRelationId,
                "DdiAvailable",
                Softdatatype.S7COMMP_SOFTDATATYPE_BBOOL,
                new POffsetInfoType_Std(),
                attributeFlags: 0x0A00);

            var browser = new Browser(expandPrimitiveArrayElements: false);
            browser.AddBlockNode(eNodeType.Root, "Axes", 0x8A0E0001, rootTypeRelationId);
            browser.SetTypeInfoContainerObjects(new List<PObject> { rootType, nestedType });
            browser.BuildTree();
            browser.BuildFlatList();

            var variable = Assert.Single(browser.GetVarInfoList());
            Assert.Equal("Axes.State.DdiAvailable", variable.Name);
            Assert.False(variable.HmiVisible);
            Assert.False(variable.HmiAccessible);
        }

        [Theory]
        [InlineData(false, 77800u)]
        [InlineData(true, 488u)]
        public void NestedFbTraceAddressesIncludeTheSelectedStorageSections(bool retain, uint expected)
        {
            var root = CreateTypeObject(100, "Hoist", Softdatatype.S7COMMP_SOFTDATATYPE_STRUCT,
                new POffsetInfoType_FbSfb { RelationId = 200, VolatileSectionOffset = 70000, RetainSectionOffset = 300 });
            var hoist = CreateTypeObject(200, "Drive", Softdatatype.S7COMMP_SOFTDATATYPE_STRUCT,
                new POffsetInfoType_FbSfb { RelationId = 300, VolatileSectionOffset = 7712, RetainSectionOffset = 100 });
            var drive = CreateTypeObject(300, "Position", Softdatatype.S7COMMP_SOFTDATATYPE_DINT,
                new POffsetInfoType_Std { OptimizedAddress = 88, NonoptimizedAddress = 25708 });
            drive.VartypeList.Elements[0].BitoffsetinfoFlags = retain ? (byte)0x80 : (byte)0;
            var browser = new Browser();
            browser.AddBlockNode(eNodeType.Root, "Axis", 0x8a0e000f, 100);
            browser.SetTypeInfoContainerObjects(new List<PObject> { root, hoist, drive });
            browser.BuildTree();
            browser.BuildFlatList();
            var variable = Assert.Single(browser.GetVarInfoList());
            Assert.Equal(expected, variable.OptAddress);
            Assert.Equal(25708u, variable.NonOptAddress);
        }

        private static POffsetInfoType DecodeStringArrayOffset(OffsetInfoType type, ushort first, ushort second)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(0x2Au); // LID
            writer.Write(0u); // Symbol CRC
            writer.Write((byte)Softdatatype.S7COMMP_SOFTDATATYPE_STRING);
            writer.Write((byte)((int)type << 4)); // High byte of big-endian attribute flags
            writer.Write((byte)0);
            writer.Write((byte)0); // Bit offset flags
            writer.Write(first);
            writer.Write(second);
            writer.Write(0u); // Optimized address
            writer.Write(0u); // Nonoptimized address
            writer.Write(1); // Lower bound
            writer.Write(6u); // Total element count
            if (type == OffsetInfoType.ArrayMDim || type == OffsetInfoType.StructElemArrayMDim)
            {
                foreach (var bound in new[] { 1, 1, 0, 0, 0, 0 })
                {
                    writer.Write(bound);
                }
                foreach (var count in new[] { 3u, 2u, 0u, 0u, 0u, 0u })
                {
                    writer.Write(count);
                }
            }

            stream.Position = 0;
            var element = new PVartypeListElement();
            Assert.Equal(stream.Length, element.Deserialize(stream));
            return element.OffsetInfoType;
        }

        /// <summary>
        /// Builds and executes a browser over one synthetic primitive PLC member.
        /// </summary>
        /// <param name="expandPrimitiveArrayElements">Selects aggregate or legacy element-expanded output.</param>
        /// <param name="memberName">The synthetic member name.</param>
        /// <param name="softdatatype">The primitive element datatype.</param>
        /// <param name="offsetInfo">The PLC array bounds and storage offsets.</param>
        /// <returns>The browser after its tree and flat-list phases have completed.</returns>
        private static Browser CreateBrowser(
            bool expandPrimitiveArrayElements,
            string memberName,
            uint softdatatype,
            POffsetInfoType offsetInfo)
        {
            const uint typeRelationId = 100;
            var typeObject = CreateTypeObject(typeRelationId, memberName, softdatatype, offsetInfo);
            var browser = new Browser(expandPrimitiveArrayElements);
            browser.AddBlockNode(eNodeType.Root, "Data", 0x8A0E0001, typeRelationId);
            browser.SetTypeInfoContainerObjects(new List<PObject> { typeObject });
            browser.BuildTree();
            browser.BuildFlatList();
            return browser;
        }

        /// <summary>
        /// Creates the minimum type-information object needed to exercise one browser member without a live PLC.
        /// </summary>
        /// <param name="relationId">The relation id used to associate this type with a root or structure member.</param>
        /// <param name="memberName">The single member name stored in the type information.</param>
        /// <param name="softdatatype">The member's S7 soft datatype.</param>
        /// <param name="offsetInfo">The member's scalar, array, or relation offset metadata.</param>
        /// <param name="attributeFlags">The raw TIA member attributes, including HMI visibility and accessibility bits.</param>
        /// <returns>A synthetic protocol type-information object.</returns>
        private static PObject CreateTypeObject(
            uint relationId,
            string memberName,
            uint softdatatype,
            POffsetInfoType offsetInfo,
            ushort attributeFlags = 0x0A00)
        {
            return new PObject
            {
                RelationId = relationId,
                VarnameList = new PVarnameList { Names = new List<string> { memberName } },
                VartypeList = new PVartypeList
                {
                    Elements = new List<PVartypeListElement>
                    {
                        new PVartypeListElement
                        {
                            LID = 0x2A,
                            Softdatatype = softdatatype,
                            AttributeFlags = attributeFlags,
                            OffsetInfoType = offsetInfo,
                        },
                    },
                },
            };
        }
    }
}
