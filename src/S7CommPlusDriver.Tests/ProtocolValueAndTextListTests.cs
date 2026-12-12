using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using S7CommPlusDriver.ClientApi;
using Xunit;

namespace S7CommPlusDriver.Tests
{
    public sealed class ProtocolValueAndTextListTests
    {
        [Fact]
        public void DateAndTimeArrayPreservesEachMillisecondDigitAndRejectsInvalidRange()
        {
            var tag = new ClientApi.PlcTagDateAndTimeArray("Test", new ItemAddress(), 0);
            var values = new[] { new DateTime(2024, 2, 29, 12, 34, 56, 123), new DateTime(2024, 2, 29, 12, 34, 56, 789) };
            tag.Value = values;
            tag.ProcessReadResult(tag.GetWriteValue(), 0);
            Assert.Equal(values, tag.Value);
            Assert.Throws<ArgumentOutOfRangeException>(() => tag.Value = new[] { new DateTime(1989, 12, 31) });
            Assert.Throws<ArgumentOutOfRangeException>(() => tag.Value = new[] { new DateTime(2090, 1, 1) });
            Assert.Equal(values, tag.Value);
        }
        [Fact]
        public void StreamedVariableResponseReportsItsOwnFunctionCode()
        {
            Assert.Equal(Functioncode.GetVarSubStreamed, new GetVarSubstreamedResponse(2).FunctionCode);
        }
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EmptyBlobPayloadsCanBeSerializedAfterDecoding(bool sparse)
        {
            var bytes = sparse
                ? new byte[] { 0x40, Datatype.Blob, 1, 0, 0, 0 }
                : new byte[] { 0, Datatype.Blob, 0, 0 };
            using var input = new MemoryStream(bytes);
            var value = PValue.Deserialize(input);
            if (sparse) Assert.Empty(Assert.IsType<ValueBlobSparseArray>(value).GetValue()[1].value);
            else Assert.Empty(Assert.IsType<ValueBlob>(value).GetValue());
            using var output = new MemoryStream();
            value.Serialize(output);
            Assert.Equal(bytes, output.ToArray());
            Assert.Equal(input.Length, input.Position);
        }

        [Fact]
        public void TimeArraysUseTheirOwnDatatypeAndDefaultArrayFlags()
        {
            var timestamps = new ulong[] { 0, 1, ulong.MaxValue };
            var timespans = new long[] { long.MinValue, -1, 0, 1, long.MaxValue };
            using var stream = new MemoryStream();
            new ValueTimestampArray(timestamps).Serialize(stream);
            new ValueTimespanArray(timespans).Serialize(stream);
            new ValueUDInt(42).Serialize(stream);
            stream.Position = 0;
            var timestampArray = Assert.IsType<ValueTimestampArray>(PValue.Deserialize(stream));
            Assert.True(timestampArray.IsArray());
            Assert.Equal(timestamps, timestampArray.GetValue());
            var timespanArray = Assert.IsType<ValueTimespanArray>(PValue.Deserialize(stream));
            Assert.True(timespanArray.IsArray());
            Assert.Equal(timespans, timespanArray.GetValue());
            Assert.Equal(42u, Assert.IsType<ValueUDInt>(PValue.Deserialize(stream)).GetValue());
            Assert.Equal(stream.Length, stream.Position);
        }

        [Fact]
        public void UnicodeWStringsUseUtf8ByteLengthsAndPreserveFollowingValues()
        {
            const string text = "Grüße 世界 😀";
            PValue[] values = {
                new ValueWString(text),
                new ValueWStringArray(new[] { text, "" }),
                new ValueWStringSparseArray(new Dictionary<uint, string> { { 1, text }, { 7, "" } })
            };
            using var stream = new MemoryStream();
            foreach (var value in values) value.Serialize(stream);
            new ValueUDInt(123).Serialize(stream);
            stream.Position = 0;
            Assert.Equal(text, Assert.IsType<ValueWString>(PValue.Deserialize(stream)).GetValue());
            Assert.Equal(new[] { text, "" }, Assert.IsType<ValueWStringArray>(PValue.Deserialize(stream)).GetValue());
            var sparse = Assert.IsType<ValueWStringSparseArray>(PValue.Deserialize(stream)).GetValue();
            Assert.Equal(text, sparse[1]);
            Assert.Equal("", sparse[7]);
            Assert.Equal(123u, Assert.IsType<ValueUDInt>(PValue.Deserialize(stream)).GetValue());
            Assert.Equal(stream.Length, stream.Position);
        }

        [Fact]
        public void ObjectDecoderAcceptsRepeatedInheritedAttributeAndKeepsLastValue()
        {
            using var stream = new MemoryStream();
            S7p.EncodeByte(stream, ElementID.Attribute);
            S7p.EncodeUInt32Vlq(stream, Ids.ObjectVariableTypeName);
            new ValueWString("Base name").Serialize(stream);
            S7p.EncodeByte(stream, ElementID.Attribute);
            S7p.EncodeUInt32Vlq(stream, Ids.ObjectVariableTypeName);
            new ValueWString("Effective name").Serialize(stream);
            S7p.EncodeByte(stream, ElementID.TerminatingObject);
            stream.Position = 0;
            var obj = new PObject();

            S7p.DecodeObject(stream, ref obj);

            var name = Assert.IsType<ValueWString>(obj.GetAttribute(Ids.ObjectVariableTypeName));
            Assert.Equal("Effective name", name.GetValue());
            Assert.Equal(stream.Length, stream.Position);
        }

        [Fact]
        public void AddressArrayOfVariantsRoundTripsCapturedWireShape()
        {
            var bytes = new byte[]
            {
                0xA0, Datatype.Variant, 0x02, 0x01, 0x02
            };

            using var input = new MemoryStream(bytes);
            var value = Assert.IsType<ValueVariantArray>(PValue.Deserialize(input));

            Assert.Equal(new uint[] { 1, 2 }, Array.ConvertAll(value.GetValue(), item => item.GetValue()));
            Assert.Equal(input.Length, input.Position);
            using var output = new MemoryStream();
            value.Serialize(output);
            Assert.Equal(bytes, output.ToArray());
        }

        [Fact]
        public void AddressArrayOfStructsDecodesNestedValuesWithoutRepeatedHeaders()
        {
            var bytes = new byte[]
            {
                0x20, Datatype.Struct, 0x02,
                0x00, 0x00, 0x01, 0x00,
                0x01, 0x00, Datatype.UDInt, 0x07, 0x00,
                0x00, 0x00, 0x01, 0x01,
                0x00
            };

            using var input = new MemoryStream(bytes);
            var value = Assert.IsType<ValueStructArray>(PValue.Deserialize(input));
            var structs = value.GetValue();

            Assert.Equal(2, structs.Length);
            Assert.Equal(0x100u, structs[0].GetValue());
            Assert.Equal(7u, Assert.IsType<ValueUDInt>(structs[0].GetStructElement(1)).GetValue());
            Assert.Equal(0x101u, structs[1].GetValue());
            Assert.Equal(input.Length, input.Position);
            using var output = new MemoryStream();
            value.Serialize(output);
            Assert.Equal(bytes, output.ToArray());
        }

        [Fact]
        public void CountedStructArrayCanStartWithThePackedDtlTypeId()
        {
            var bytes = new byte[]
            {
                0x10, Datatype.Struct, 0x02,
                0x00, 0x00, 0x43, 0x00, 0x00,
                0x00, 0x00, 0x01, 0x00,
                0x01, 0x00, Datatype.UDInt, 0x07, 0x00
            };

            using var input = new MemoryStream(bytes);
            var values = Assert.IsType<ValueStructArray>(PValue.Deserialize(input)).GetValue();

            Assert.Equal(2, values.Length);
            Assert.Equal(0x4300u, values[0].GetValue());
            Assert.Equal(0x100u, values[1].GetValue());
            Assert.Equal(7u, Assert.IsType<ValueUDInt>(values[1].GetStructElement(1)).GetValue());
            Assert.Equal(input.Length, input.Position);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void PackedDtlArrayReadsAllElementsAndWritesOnePackedPayload(bool singleElement)
        {
            var bytes = new byte[]
            {
                0x10, Datatype.Struct, 0x02, 0x00, 0x00, 0x43,
                0x10, 0xFF, 0x4A, 0xD6, 0xDF, 0xD5, 0x77, 0x4C,
                0x88, 0x02, 0x0C, singleElement ? (byte)0x0C : (byte)0x18,
                0x07, 0xE8, 0x02, 0x1D, 0x00, 0x0C, 0x22, 0x38, 0x07, 0x5B, 0xCD, 0x15,
                0x07, 0xE9, 0x03, 0x01, 0x00, 0x17, 0x3B, 0x3A, 0x3A, 0xDE, 0x68, 0xB1
            };
            if (singleElement)
            {
                Array.Resize(ref bytes, bytes.Length - 12);
            }
            using var input = new MemoryStream();
            input.Write(bytes, 0, bytes.Length);
            new ValueUDInt(42).Serialize(input);
            input.Position = 0;
            var value = Assert.IsType<ValueStructArray>(PValue.Deserialize(input));
            Assert.Equal(42u, Assert.IsType<ValueUDInt>(PValue.Deserialize(input)).GetValue());

            var tag = new ClientApi.PlcTagDTLArray("DB.Dtls", new ItemAddress(), Softdatatype.S7COMMP_SOFTDATATYPE_DTL);
            tag.ProcessReadResult(value, 0);

            Assert.Equal(PlcTagQC.TAG_QUALITY_GOOD, tag.Quality);
            var firstDate = new DateTime(2024, 2, 29, 12, 34, 56);
            Assert.Equal(singleElement ? new[] { firstDate } : new[] { firstDate, new DateTime(2025, 3, 1, 23, 59, 58) }, tag.Value);
            Assert.Equal(singleElement ? new uint[] { 123456789 } : new uint[] { 123456789, 987654321 }, tag.ValueNanosecond);
            Assert.All(tag.DTLInterfaceTimestamps, timestamp => Assert.Equal(0x10ff4ad6dfd5774cUL, timestamp));

            var indexedTag = new ClientApi.PlcTagDTL("DB.Dtls[0]", new ItemAddress(), Softdatatype.S7COMMP_SOFTDATATYPE_DTL);
            indexedTag.ProcessReadResult(value, 0);
            Assert.Equal(singleElement ? PlcTagQC.TAG_QUALITY_GOOD : PlcTagQC.TAG_QUALITY_BAD, indexedTag.Quality);
            if (singleElement)
            {
                Assert.Equal(firstDate, indexedTag.Value);
                Assert.Equal(123456789u, indexedTag.ValueNanosecond);
            }

            using var output = new MemoryStream();
            Assert.Equal(bytes.Length, value.Serialize(output));
            Assert.Equal(bytes, output.ToArray());
            output.SetLength(0);
            Assert.Equal(bytes.Length, tag.GetWriteValue().Serialize(output));
            Assert.Equal(bytes, output.ToArray());
        }

        [Theory]
        [InlineData(11)]
        [InlineData(13)]
        public void PackedDtlArrayRejectsPartialOrTruncatedElements(byte payloadLength)
        {
            using var input = new MemoryStream(new byte[]
            {
                0x10, Datatype.Struct, 0x02, 0x00, 0x00, 0x43,
                0x10, 0xFF, 0x4A, 0xD6, 0xDF, 0xD5, 0x77, 0x4C,
                0x88, 0x02, 0x0C, payloadLength,
                0x07, 0xE8, 0x02, 0x1D, 0x00, 0x0C, 0x22, 0x38, 0x07, 0x5B, 0xCD, 0x15
            });

            Assert.Throws<InvalidDataException>(() => PValue.Deserialize(input));
        }

        [Fact]
        public void PackedDtlArrayRejectsDifferentInterfaceTimestampsForAWholeArrayWrite()
        {
            var tag = new ClientApi.PlcTagDTLArray("DB.Dtls", new ItemAddress(), Softdatatype.S7COMMP_SOFTDATATYPE_DTL)
            {
                Value = new[] { new DateTime(2024, 2, 29), new DateTime(2025, 3, 1) },
                DTLInterfaceTimestamps = new ulong[] { 11, 22 }
            };

            Assert.Throws<InvalidOperationException>(() => tag.GetWriteValue());
        }

        [Fact]
        public void NullArrayConsumesOnlyItsCount()
        {
            var bytes = new byte[] { 0x10, Datatype.Null, 0x03 };

            using var input = new MemoryStream(bytes);
            var value = Assert.IsType<ValueNullArray>(PValue.Deserialize(input));

            Assert.Equal(3u, value.Count);
            Assert.Equal(input.Length, input.Position);
        }

        [Fact]
        public void CpuProjectNameIsOptionalForOlderFirmware()
        {
            Assert.Null(S7CommPlusMetadataService.GetOptionalCpuProjectName(new ValueNull()));
            Assert.Null(S7CommPlusMetadataService.GetOptionalCpuProjectName(new ValueWStringArray(Array.Empty<string>())));
            Assert.Equal(
                "Project",
                S7CommPlusMetadataService.GetOptionalCpuProjectName(
                    new ValueWStringArray(new[] { "Version 1", "Version 2", "Project" })));
        }

        [Fact]
        public void AddressArrayOfS7StringDescriptorsConsumesEveryLength()
        {
            var bytes = new byte[] { 0x20, Datatype.S7String, 0x02, 0x0A, 0x14 };

            using var input = new MemoryStream(bytes);
            var value = Assert.IsType<ValueS7StringArray>(PValue.Deserialize(input));

            Assert.Equal(new uint[] { 10, 20 }, Array.ConvertAll(value.GetValue(), item => item.MaximumLength));
            Assert.Equal(input.Length, input.Position);
        }

        [Fact]
        public void TextListEntriesUseSigned32BitValuesAndEightByteRecords()
        {
            var listTable = new byte[26];
            BinaryPrimitives.WriteUInt32LittleEndian(listTable.AsSpan(16), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(listTable.AsSpan(20), 0x1234);
            BinaryPrimitives.WriteUInt32LittleEndian(listTable.AsSpan(22), 16);

            var entryTable = new byte[36];
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(16), 2);
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(20), 70_000);
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(24), 8);
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(28), UInt32.MaxValue);
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(32), 15);

            var stringTable = new byte[21];
            WriteText(stringTable, 8, "Alpha");
            WriteText(stringTable, 15, "Last");
            var lists = new List<S7CommPlusTextList>();

            var result = S7CommPlusTextListService.DecodeTextListLibrary(
                listTable,
                entryTable,
                stringTable,
                1031,
                S7CommPlusTextListScope.LanguageSpecific,
                lists);

            Assert.Equal(0, result);
            var list = Assert.Single(lists);
            Assert.Equal(0x1234, list.ListId);
            Assert.Collection(
                list.Entries,
                entry =>
                {
                    Assert.Equal(70_000, entry.From);
                    Assert.Equal("Alpha", entry.Text);
                },
                entry =>
                {
                    Assert.Equal(-1, entry.From);
                    Assert.Equal("Last", entry.Text);
                });
        }

        [Fact]
        public void TextListEntriesSupportLegacySixByteRecords()
        {
            var listTable = new byte[26];
            BinaryPrimitives.WriteUInt32LittleEndian(listTable.AsSpan(16), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(listTable.AsSpan(20), 0x0042);
            BinaryPrimitives.WriteUInt32LittleEndian(listTable.AsSpan(22), 16);

            var entryTable = new byte[32];
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(16), 2);
            BinaryPrimitives.WriteUInt16LittleEndian(entryTable.AsSpan(20), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(22), 8);
            BinaryPrimitives.WriteUInt16LittleEndian(entryTable.AsSpan(26), UInt16.MaxValue);
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(28), 15);

            var stringTable = new byte[21];
            WriteText(stringTable, 8, "Alpha");
            WriteText(stringTable, 15, "Last");
            var lists = new List<S7CommPlusTextList>();

            var result = S7CommPlusTextListService.DecodeTextListLibrary(
                listTable,
                entryTable,
                stringTable,
                1031,
                S7CommPlusTextListScope.LanguageSpecific,
                lists);

            Assert.Equal(0, result);
            var list = Assert.Single(lists);
            Assert.Equal(0x0042, list.ListId);
            Assert.Collection(
                list.Entries,
                entry =>
                {
                    Assert.Equal(1, entry.From);
                    Assert.Equal("Alpha", entry.Text);
                },
                entry =>
                {
                    Assert.Equal(UInt16.MaxValue, entry.From);
                    Assert.Equal("Last", entry.Text);
                });
        }

        [Theory]
        [InlineData(8)]
        [InlineData(16)]
        public void TextListEntriesReuseEqualStringsAcrossLibraryOffsets(int secondOffset)
        {
            var listTable = new byte[26];
            BinaryPrimitives.WriteUInt32LittleEndian(listTable.AsSpan(16), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(listTable.AsSpan(20), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(listTable.AsSpan(22), 16);
            var entryTable = new byte[36];
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(16), 2);
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(20), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(24), 8);
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(28), 2);
            BinaryPrimitives.WriteUInt32LittleEndian(entryTable.AsSpan(32), (uint)secondOffset);
            var stringTable = new byte[24];
            WriteText(stringTable, 8, "Same");
            WriteText(stringTable, secondOffset, "Same");
            var lists = new List<S7CommPlusTextList>();

            var result = S7CommPlusTextListService.DecodeTextListLibrary(
                listTable,
                entryTable,
                stringTable,
                1031,
                S7CommPlusTextListScope.LanguageSpecific,
                lists);

            Assert.Equal(0, result);
            var list = Assert.Single(lists);
            Assert.Same(list.Entries[0].Text, list.Entries[1].Text);
        }

        [Fact]
        public void LargeTextListsPreserveExactMatchesGapsAndFirstMatchPriority()
        {
            var entries = new List<S7CommPlusTextListEntry>();
            for (var i = -32; i <= 32; i += 2)
            {
                entries.Add(new S7CommPlusTextListEntry(i, i, i.ToString()));
            }
            var sorted = new S7CommPlusTextList(1, 1031, S7CommPlusTextListScope.LanguageSpecific, entries);
            foreach (var entry in entries)
            {
                Assert.True(sorted.TryResolve(entry.From, out var text));
                Assert.Equal(entry.Text, text);
                Assert.False(sorted.TryResolve(entry.From + 1, out var missing));
                Assert.Null(missing);
            }
            Assert.False(sorted.TryResolve(int.MinValue, out _));
            Assert.False(sorted.TryResolve(int.MaxValue, out _));

            entries.Insert(0, new S7CommPlusTextListEntry(-32, 32, "Range"));
            entries.Add(new S7CommPlusTextListEntry(0, 0, "Duplicate"));
            var mixed = new S7CommPlusTextList(1, 1031, S7CommPlusTextListScope.LanguageSpecific, entries);
            Assert.True(mixed.TryResolve(0, out var exact));
            Assert.Equal("0", exact);
            Assert.True(mixed.TryResolve(1, out var range));
            Assert.Equal("Range", range);
        }

        [Fact]
        public void TextListResolutionUsesExactValuesBeforeRangesWithoutChangingEntryOrder()
        {
            var entries = new[]
            {
                new S7CommPlusTextListEntry(10, 20, "Range"),
                new S7CommPlusTextListEntry(15, 15, "Exact"),
                new S7CommPlusTextListEntry(1, 1, "First")
            };
            var list = new S7CommPlusTextList(1, 1031, S7CommPlusTextListScope.LanguageSpecific, entries);

            Assert.True(list.TryResolve(15, out var exactText));
            Assert.True(list.TryResolve(16, out var rangeText));
            Assert.Equal("Exact", exactText);
            Assert.Equal("Range", rangeText);
            Assert.Equal(entries, list.Entries);
        }

        private static void WriteText(byte[] destination, int offset, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            BinaryPrimitives.WriteUInt16LittleEndian(destination.AsSpan(offset), (ushort)bytes.Length);
            bytes.CopyTo(destination.AsSpan(offset + 2));
        }
    }
}
