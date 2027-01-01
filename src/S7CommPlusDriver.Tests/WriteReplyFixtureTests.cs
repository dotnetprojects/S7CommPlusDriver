using System;
using System.IO;
using System.Linq;
using Xunit;

namespace S7CommPlusDriver.Tests
{
    // gijzelaerr/s7commplus-python #194, tests/test_s7_unit.py, CPU 1512C-1 PN V2.9.
    public sealed class WriteReplyFixtureTests
    {
        private const ulong InvalidType = 0x800989001176FFFE;
        private const string Partial = "908b90808083ca8013";

        private static SetMultiVariablesResponse Read(string body)
        {
            // Prepend sequence number and transport flags to the captured response body.
            string hex = "000100" + body;
            using var stream = new MemoryStream(Enumerable.Range(0, hex.Length / 2)
                .Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray());
            var response = new SetMultiVariablesResponse(ProtocolVersion.V2);
            response.Deserialize(stream);
            return response;
        }

        [Theory]
        [InlineData(Partial + "01c082b19080c5edfffe0000", 1, "1")]
        [InlineData(Partial + "02c082b19080c5edfffe00814200000000", 2, "2")]
        [InlineData(Partial + "01c082b19080c5edfffe00814a00000000", 2, "1")]
        [InlineData(Partial + "02c082b19080c5edfffe00815200000000", 3, "2")]
        [InlineData(Partial + "01c082b19080c5edfffe02c082b19080c5edfffe00815e00000000", 2, "12")]
        [InlineData("0000816400000000", 2, "")]
        public void AppliesOnlyRefusedItemsToCurrentChunk(string body, int count, string refused)
        {
            var result = Enumerable.Repeat(0UL, count + 2).ToList();
            var response = Read(body);
            Assert.True(response.TryApplyWriteErrors(result, 1, count));
            Assert.Equal(0UL, result[0]);
            for (int i = 1; i <= count; i++)
                Assert.Equal(refused.Contains(i.ToString()) ? InvalidType : 0UL, result[i]);
            Assert.Equal(0UL, result[count + 1]);
        }

        [Theory]
        [InlineData(0x8020AB001992FFF4UL)]
        [InlineData(0x202C800100000013UL)]
        public void OtherServiceOrSourceRefusesWholeBatch(ulong status)
        {
            var response = Read(Partial + "01c082b19080c5edfffe0000");
            response.ReturnValue = status;
            var errors = Enumerable.Repeat(0UL, 2).ToList();
            Assert.False(response.TryApplyWriteErrors(errors, 0, 2));
            Assert.All(errors, error => Assert.Equal(0UL, error));
        }

        [Theory]
        [InlineData("0000")]
        [InlineData("01000000")]
        [InlineData("010103010000")]
        public void RejectsEmptyOrInvalidPartialListBeforeApplyingAnyItems(string list)
        {
            var errors = Enumerable.Repeat(0UL, 3).ToList();
            Assert.False(Read(Partial + list).TryApplyWriteErrors(errors, 0, 2));
            Assert.All(errors, error => Assert.Equal(0UL, error));
        }

        [Theory]
        [InlineData("")]
        [InlineData("01c082")]
        [InlineData("010101010000")]
        public void RejectsMissingTruncatedOrDuplicateItems(string list)
        {
            Assert.Throws<InvalidDataException>(() => Read(Partial + list));
        }
    }
}
