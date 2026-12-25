using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace S7CommPlusDriver
{
    public sealed partial class S7CommPlusClient
    {
        /// <summary>
        /// Browses block headers and their change markers together, without reading code or DB values.
        /// Missing entries cannot be validated and must be read directly. Marker strings are opaque
        /// and are only comparable for the same block on the same controller.
        /// </summary>
        public Task<(IReadOnlyList<S7CommPlusBlockInfo> Blocks, IReadOnlyDictionary<uint, string> Stamps)>
            BrowseBlocksWithChangeStampsAsync(CancellationToken cancellationToken = default)
        {
            return ExecuteReadOperationAsync("BrowseBlocksWithChangeStamps", session =>
            {
                var stamps = new Dictionary<uint, string>();
                List<S7CommPlusBlockInfo> blocks;
                var error = session is S7CommPlusProtocolSession protocol
                    ? protocol.BrowseBlocksWithChangeStamps(stamps, out blocks)
                    : session.BrowseBlocks(out blocks);
                ThrowIfError("BrowseBlocksWithChangeStamps", error);
                return ((IReadOnlyList<S7CommPlusBlockInfo>)blocks, (IReadOnlyDictionary<uint, string>)stamps);
            }, _options.BrowseTimeout, cancellationToken);
        }
    }

    internal partial class S7CommPlusProtocolSession
    {
        internal int BrowseBlocksWithChangeStamps(Dictionary<uint, string> stamps, out List<S7CommPlusBlockInfo> blocks)
            => Metadata.BrowseBlocks(out blocks, stamps);
    }
}
