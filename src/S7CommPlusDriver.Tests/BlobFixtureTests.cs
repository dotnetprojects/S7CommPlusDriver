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
