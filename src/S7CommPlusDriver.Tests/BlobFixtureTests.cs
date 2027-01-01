using System;
using System.IO;
using System.Linq;
using Xunit;

namespace S7CommPlusDriver.Tests
{
    public sealed class BlobFixtureTests
    {
        private static byte[] Hex(string hex) => Enumerable.Range(0, hex.Length / 2)
            .Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();

        // S7-1500 captures from gijzelaerr/s7commplus-python #227, tests/test_s7_codec.py.
        [Fact]
        public void ReadsSparseAlarmTextsAndStopsAtNextAttribute()
        {
            const string capture =
                "QBSgpIABAIEJT25lIG9mIHRoZSBwYXJ0cyBpcyBzdHVjayBvbiB0aGUgbGluZSwgc28gdGhlIGxpbmUgaGFzIGJlZW4gc3RvcHBlZC4gUGxl" +
                "YXNlIGFja25vd2xlZGdlIHRoZSBhbGFybSBhbmQgcmVwb3J0IHRoZSBpc3N1ZSB0byB0aGUgc2FmZXR5IHRlYW2gpIACADpFUlJPUjogKEA1" +
                "JXNAKSBNYWNoaW5lIEAxJWRAIC0gU3RhdHVzOiBFcnJvciAtIFN0dWNrIHBhcnQuoKSAAwALQk1LOiBANSVzQCCgpIAGABxBbGFybSBjbGFz" +
                "czogQWNrbm93bGVkZ2VtZW50oKSACQA0Q29udGFjdDogKE5hbWUgb2YgdGhlIGNvbnRhY3QgcGVyc29uIGZvciB0aGlzIGFsYXJtKQA=";
            using var stream = new MemoryStream(Convert.FromBase64String(capture).Concat(new byte[] { 0xff }).ToArray());
            var entries = Assert.IsType<ValueBlobSparseArray>(PValue.Deserialize(stream)).GetValue();
            Assert.Equal(new uint[] { 0x04090001, 0x04090002, 0x04090003, 0x04090006, 0x04090009 },
                entries.Keys.OrderBy(key => key).ToArray());
            Assert.Equal("Alarm class: Acknowledgement", System.Text.Encoding.UTF8.GetString(entries[0x04090006].value));
            Assert.Equal(0xff, stream.ReadByte());
        }

        [Fact]
        public void ReadsDynamicTextLibraryOffsetAreaAndLeavesTerminator()
        {
            const string capture =
                "IBQDAHwCAAAAAAAAACAAAAB8AAAADQAAABUADooQAAAAFwAOiiYAAAAlAA6KPAAAACcADopGAAAAOAAOilwAAAA5AA6KZgAAADsADopwAAAA" +
                "PgAOinoAAABBAA6KhAAAAEIADoqOAAAASwAOipgAAABPAA6KtAAAAAAAforKAAAAAIQGAgAAAAAAAAAQAAAABgIAAAMAAAABABAAAAACAB4A" +
                "AAADACwAAAADAAAAAQA6AAAAAgBIAAAAAwBWAAAAAQAAAAEAZAAAAAMAAAABAHIAAAACAIUAAAADAJgAAAABAAAAAQCmAAAAAQAAAAEAyAAA" +
                "AAEAAAABAOoAAAABAAAAAQAMAQAAAQAAAAEALgEAAAEAAAABAFABAAAEAAAAAQByAQAAAgCFAQAAAwCYAQAABACrAQAAAwAAAAEAvgEAAAIA" +
                "0QEAAAMA5AEAADQAAAACAPIBAAADAAoCAAAEACICAAAFADoCAAAGAFICAAANAGoCAAAPAIICAAAQAJoCAAARALICAAASAMoCAAATAOICAAAV" +
                "APoCAAAWABIDAAAYACoDAAAZAEIDAAAbAFoDAAAcAHIDAAAeAIoDAAAfAKIDAAAhALoDAAAiANIDAAAkAOoDAAAlAAIEAAAoABoEAAApADIE" +
                "AABeAEoEAABfAGIEAACAAHoEAAD/AJIEAAACAaoEAAADAcIEAAAEAdoEAAAFAfIEAAAGAQoFAAANASIFAAAQAToFAAARAVIFAAASAWoFAAAV" +
                "AYIFAAAWAZoFAAAYAbIFAAAZAcoFAAAbAeIFAAAcAfoFAAAeARIGAAAfASoGAAAhAUIGAAAiAVoGAAAkAXIGAAAlAYoGAAAoAaIGAAD/AboG" +
                "AAAAjVICAAAAAAAAAAgAAADSBgAAAgAAAAEIAAAA/xcAAAACAAAAARsAAAD/JwAAAAIAAAABKwAAAP9aAAAAAgAAAAFeAAAA/20AAAACAAAA" +
                "AXEAAAD/fQAAAAIAAAABgQAAAP+wAAAAAgAAAAG0AAAA/7oAAAADAAAAAb4AAAD+GQEAAP8sAQAAAwAAAAEwAQAA/osBAAD/ngEAAAIAAAAB" +
                "ogEAAP/9AQAABgAAAAABAgAAAQ0CAAACTgIAAAVbAgAACHkCAAD/rwIAAAYAAAAAswIAAAG/AgAAAgADAAAFDQMAAAgrAwAA/2EDAAAGAAAA" +
                "AGUDAAABcQMAAAK0AwAABcEDAAAI4gMAAP8YBAAABgAAAAAcBAAAASgEAAACawQAAAV4BAAACJkEAAD/zwQAAAYAAAAA0wQAAAHfBAAAAh0F" +
                "AAAFKgUAAAhJBQAA/5oFAAAGAAAAAJ4FAAABqgUAAALoBQAABfUFAAAIFAYAAP9lBgAAAwAAAAFpBgAA/tYGAAD/4wYAAAMAAAAB5wYAAP5U" +
                "BwAA/2EHAAADAAAAAWUHAAD+4AcAAP/tBwAAAwAAAAHxBwAA/kIIAAD/TwgAAAMAAAABUwgAAP6rCAAA/7wIAAADAAAAAcAIAAD+GAkAAP8p" +
                "CQAAAgAAAAEtCQAA/4UJAAAEAAAAAIkJAAABvAkAAAIYCgAA/yEKAAAEAAAAACUKAAABWAoAAAKoCgAA/7EKAAAEAAAAALUKAAAB6AoAAAIq" +
                "CwAA/zMLAAAEAAAAADcLAAABagsAAAK2CwAA/78LAAAEAAAAAMMLAAAB9gsAAAJCDAAA/0sMAAAEAAAAAE8MAAABggwAAALpDAAA//IMAAAE" +
                "AAAAAPYMAAABKQ0AAAKGDQAA/48NAAAEAAAAAJMNAAABxg0AAAIkDgAA/y0OAAAEAAAAADEOAAABZA4AAALRDgAA/9oOAAAEAAAAAN4OAAAB" +
                "EQ8AAAJ+DwAA/4cPAAAEAAAAAIsPAAABvg8AAAImEAAA/y8QAAAEAAAAADMQAAABZhAAAALHEAAA/9AQAAAEAAAAANQQAAABBxEAAAJ1EQAA" +
                "/34RAAAEAAAAAIIRAAABtREAAAIlEgAA/y4SAAAEAAAAADISAAABZRIAAALhEgAA/+oSAAAEAAAAAO4SAAABIRMAAAKREwAA/5oTAAAEAAAA" +
                "AJ4TAAAB0RMAAAJNFAAA/1YUAAAEAAAAAFoUAAABjRQAAALfFAAA/+gUAAAEAAAAAOwUAAABHxUAAAJ+FQAA/4cVAAAEAAAAAIsVAAABvhUA" +
                "AAIgFgAA/ykWAAAEAAAAAC0WAAABYBYAAALOFgAA/9cWAAAEAAAAANsWAAABDhcAAAJwFwAA/3kXAAAEAAAAAH0XAAABsBcAAAIeGAAA/ycY" +
                "AAAEAAAAACsYAAABXhgAAAKrGAAA/7QYAAAEAAAAALgYAAAB6xgAAAI8GQAA/0UZAAAEAAAAAEkZAAABfBkAAALRGQAA/9oZAAAEAAAAAN4Z" +
                "AAABERoAAAJsGgAA/3UaAAAEAAAAAHkaAAABrBoAAALFGgAA/84aAAAEAAAAANIaAAABBRsAAAJSGwAA/1sbAAAEAAAAAF8bAAABkhsAAALu" +
                "GwAA//cbAAAEAAAAAPsbAAABLhwAAAJ+HAAA/4ccAAAEAAAAAIscAAABvhwAAAIAHQAA/wkdAAAEAAAAAA0dAAABQB0AAAKMHQAA/5UdAAAE" +
                "AAAAAJkdAAABzB0AAAIYHgAA/yEeAAAEAAAAACUeAAABWB4AAAK/HgAA/8geAAAEAAAAAMweAAAB/x4AAAJdHwAA/2YfAAAEAAAAAGofAAAB" +
                "nR8AAAIKIAAA/xMgAAAEAAAAABcgAAABSiAAAAK3IAAA/8AgAAAEAAAAAMQgAAAB9yAAAAJYIQAA/2EhAAAEAAAAAGUhAAABmCEAAAIGIgAA" +
                "/w8iAAAEAAAAABMiAAABRiIAAAK2IgAA/78iAAAEAAAAAMMiAAAB9iIAAAJyIwAA/3sjAAAEAAAAAH8jAAABsiMAAAIiJAAA/yskAAAEAAAA" +
                "AC8kAAABYiQAAALeJAAA/+ckAAAEAAAAAOskAAABHiUAAAJwJQAA/3klAAAEAAAAAH0lAAABsCUAAAIPJgAA/xgmAAAEAAAAABwmAAABTyYA" +
                "AAKxJgAA/7omAAAEAAAAAL4mAAAB8SYAAAJfJwAA/2gnAAAEAAAAAGwnAAABnycAAAIBKAAA/wooAAAEAAAAAA4oAAABQSgAAAKvKAAA/7go" +
                "AAAEAAAAALwoAAAB7ygAAAI8KQAA/0UpAAAEAAAAAEkpAAABfCkAAALJKQAA/9IpAAA=";
            using var stream = new MemoryStream(Convert.FromBase64String(capture).Concat(new byte[] { 0xa2 }).ToArray());
            var entries = Assert.IsType<ValueBlobArray>(PValue.Deserialize(stream)).GetValue();
            Assert.Equal(new[] { 124, 518, 1746 }, entries.Select(blob => blob.GetValue().Length).ToArray());
            Assert.Equal(2399L, stream.Position);
            Assert.Equal(0xa2, stream.ReadByte());
        }

        // #307, tests/test_s7_subscription.py: an empty array must not consume the next item.
        [Theory]
        [InlineData("20")]
        [InlineData("40")]
        [InlineData("a0")]
        [InlineData("c0")]
        public void EmptyNotificationArrayPreservesFollowingValue(string flags)
        {
            using var stream = new MemoryStream(Hex("704000250004000000000309019200000002" + flags +
                "1400920000000300022a00"));
            var notification = new Notification(ProtocolVersion.V2);
            notification.Deserialize(stream);
            if (flags == "20" || flags == "a0")
                Assert.Empty(Assert.IsType<ValueBlobArray>(notification.Values[2]).GetValue());
            else
                Assert.Empty(Assert.IsType<ValueBlobSparseArray>(notification.Values[2]).GetValue());
            Assert.Equal((byte)42, Assert.IsType<ValueUSInt>(notification.Values[3]).GetValue());
        }

        [Theory]
        [InlineData("301400")]
        [InlineData("501400")]
        [InlineData("601400")]
        [InlineData("d01400")]
        [InlineData("401402000001000002000000")]
        [InlineData("2014020001aa0005bb")]
        [InlineData("20147f0000")]
        public void RejectsConflictingShapesDuplicateKeysAndTruncatedArrays(string hex)
        {
            using var stream = new MemoryStream(Hex(hex));
            Assert.Throws<InvalidDataException>(() => PValue.Deserialize(stream));
        }

        // gijzelaerr/s7commplus-python #259, tests/test_s7_codec.py, CPU 1512SP F-1 PN V1.8.4.
        private const string AlarmDint = "90808007000000000000000081030400067932";

        // gijzelaerr/s7commplus-python #322, CPU 1511-1 PN V2.9.9, attribute 7921.
        [Fact]
        public void ReadsMembersUpToTerminatingKeyAndLeavesNextAttribute()
        {
            const string members = "8e39001400008e3a00140054" +
                "0100000101000002000007d000000020e2042900d68f4d99864872284ada895cc7cc86c42e1fc2c04c6b9f557d4144cd" +
                "00000020c697c1c98244be9ab2fd3af3afda75bc99b42f2b46c9c40faac6da8b85ed19eb";
            using var stream = new MemoryStream(Hex("00148e38000000000000000000" + members + "00a3"));
            var blob = Assert.IsType<ValueBlob>(PValue.Deserialize(stream));
            Assert.Equal(1848u, blob.BlobRootId);
            Assert.True(blob.HasBlobType);
            Assert.Equal(0u, blob.BlobType);
            Assert.Equal(Hex(members), blob.GetValue());
            Assert.Equal(0xa3, stream.ReadByte());
        }

        [Theory]
        [InlineData("")]
        [InlineData("0500140003aa")]
        public void RejectsTruncatedMembers(string members)
        {
            using var stream = new MemoryStream(Hex("001402000000000000000000" + members));
            Assert.Throws<InvalidDataException>(() => PValue.Deserialize(stream));
        }

        [Fact]
        public void ReadsAlarmAssociatedValueWithMultibyteFlags()
        {
            using var stream = new MemoryStream(Hex("0014" + AlarmDint));
            var blob = Assert.IsType<ValueBlob>(PValue.Deserialize(stream));
            Assert.Equal(0x02000007u, blob.BlobRootId);
            Assert.Equal(0x83u, blob.BlobType);
            Assert.Equal(Hex("00067932"), blob.GetValue());
            Assert.Equal(stream.Length, stream.Position);
        }

        [Fact]
        public void SparseArrayUsesSameAlarmElementLayout()
        {
            using var stream = new MemoryStream(Hex("401401" + AlarmDint + "00"));
            var array = Assert.IsType<ValueBlobSparseArray>(PValue.Deserialize(stream));
            Assert.Equal(Hex("00067932"), array.GetValue()[1].value);
            Assert.Equal(stream.Length, stream.Position);
        }
    }
}
