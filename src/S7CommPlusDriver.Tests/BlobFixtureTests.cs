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
