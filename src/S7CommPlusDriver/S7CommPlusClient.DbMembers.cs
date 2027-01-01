using S7CommPlusDriver.ClientApi;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace S7CommPlusDriver
{
    /// <summary>
    /// Physical location of a scalar member from online PLC type information.
    /// BitOffset is relative to the selected DB storage section, not a symbolic access ID.
    /// For an optimized DB use its retain or volatile section. For a standard DB use classic storage.
    /// </summary>
    public sealed record S7CommPlusDbMember(uint DbNumber, uint DbRelationId, uint TypeInfoRelationId,
        uint Softdatatype, string DataType, bool Optimized, bool Retain, uint BitOffset, int BitSize);

    public sealed partial class S7CommPlusClient
    {
        /// <summary>
        /// Resolve relative BOOL, BYTE and USINT member paths in a single DB, including indexed
        /// array elements. Quote names containing periods or brackets. Unsupported, ambiguous,
        /// absent or out-of-range members are omitted. Only type metadata is read.
        /// Resolve again after a program change.
        /// </summary>
        public Task<IReadOnlyDictionary<string, S7CommPlusDbMember>> ResolveDbMembersAsync(
            uint dbRelationId, IEnumerable<string> paths, CancellationToken cancellationToken = default)
            => ResolveDbMembersCoreAsync(dbRelationId, paths, false, cancellationToken);

        /// <summary>Resolve only types published in the type container. For servers
        /// that expose a project export but cannot handle individual system type requests.</summary>
        public Task<IReadOnlyDictionary<string, S7CommPlusDbMember>> ResolvePublishedDbMembersAsync(
            uint dbRelationId, IEnumerable<string> paths, CancellationToken cancellationToken = default)
            => ResolveDbMembersCoreAsync(dbRelationId, paths, true, cancellationToken);

        private Task<IReadOnlyDictionary<string, S7CommPlusDbMember>> ResolveDbMembersCoreAsync(
            uint dbRelationId, IEnumerable<string> paths, bool publishedOnly, CancellationToken cancellationToken)
        {
            if ((dbRelationId >> 16) != 0x8A0E || (dbRelationId & 0xFFFF) == 0)
                throw new ArgumentOutOfRangeException(nameof(dbRelationId));
            if (paths == null) throw new ArgumentNullException(nameof(paths));
            var requested = paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.Ordinal).ToArray();
            const string operation = "ResolveDbMembers";
            return ExecuteReadOperationAsync<IReadOnlyDictionary<string, S7CommPlusDbMember>>(operation, session =>
            {
                if (session is not S7CommPlusProtocolSession protocol) throw new NotSupportedException(operation);
                var result = new Dictionary<string, S7CommPlusDbMember>(StringComparer.Ordinal);
                if (requested.Length == 0) return result;

                // The DB number need not match its FB. Read the actual root type RID via LID 1.
                var address = new ItemAddress { AccessArea = dbRelationId, AccessSubArea = Ids.DB_ValueActual };
                address.AddLocalId(1);
                ThrowIfError(operation, session.ReadValues(new List<ItemAddress> { address }, out var values, out var errors));
                if (errors.Count != 1 || errors[0] != 0 || values.Count != 1 ||
                    values[0] is not ValueRID rid || rid.GetValue() == 0) return result;

                // Index each returned type once for large batches of GRAPH steps or CEM nodes.
                var types = new Dictionary<uint, Dictionary<string, PVartypeListElement>>();
                if (publishedOnly)
                {
                    ThrowIfError(operation, protocol.GetTypeInformation(Ids.ObjectOMSTypeInfoContainer, out var published));
                    foreach (var obj in published)
                        if (!types.ContainsKey(obj.RelationId)) types.Add(obj.RelationId, S7CommPlusProtocolSession.IndexDbFields(obj));
                }
                Dictionary<string, PVartypeListElement> Load(uint id)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (types.TryGetValue(id, out var cached)) return cached;
                    if (publishedOnly) return null;
                    ThrowIfError(operation, protocol.GetTypeInformation(id, out var objects));
                    foreach (var obj in objects)
                        if (!types.ContainsKey(obj.RelationId)) types.Add(obj.RelationId, S7CommPlusProtocolSession.IndexDbFields(obj));
                    if (!types.ContainsKey(id)) types.Add(id, null);
                    return types[id];
                }

                foreach (var path in requested)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var member = S7CommPlusProtocolSession.ResolveDbMember(dbRelationId, rid.GetValue(), path, Load);
                    if (member != null) result.Add(path, member);
                }
                return result;
            }, _options.BrowseTimeout, cancellationToken);
        }
    }

    internal partial class S7CommPlusProtocolSession
    {
        internal static Dictionary<string, PVartypeListElement> IndexDbFields(PObject type)
        {
            var names = type?.VarnameList?.Names;
            var fields = type?.VartypeList?.Elements;
            if (names == null || fields == null || names.Count != fields.Count) return null;
            var index = new Dictionary<string, PVartypeListElement>(names.Count, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < names.Count; i++)
            {
                var name = names[i];
                if (string.IsNullOrEmpty(name)) continue;
                // Keep duplicate keys unresolved, including names differing only in case.
                index[name] = index.ContainsKey(name) ? null : fields[i];
            }
            return index;
        }

        internal static S7CommPlusDbMember ResolveDbMember(uint db, uint root, string path,
            Func<uint, Dictionary<string, PVartypeListElement>> load)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var typeId = root;
            var pos = 0;
            uint bytes = 0, volatileBase = 0, retainBase = 0;
            bool optimized = false, retain = false;
            while (pos < path.Length)
            {
                var first = pos == 0;
                if (!TryMemberName(path, ref pos, out var name)) return null;
                var fields = load(typeId);
                if (fields == null || !fields.TryGetValue(name, out var field)) return null;
                var offset = field?.OffsetInfoType;
                if (offset == null) return null;
                if (first) optimized = field.GetAttributeFlagOptimizedAccess();
                retain |= field.GetBitoffsetinfoFlagRetain();
                try
                {
                    checked
                    {
                        bytes += optimized ? offset.OptimizedAddress : offset.NonoptimizedAddress;
                        if (!TryDbIndex(field, path, ref pos, out var index)) return null;
                        if (offset is IOffsetInfoType_Relation relation)
                        {
                            if (pos == path.Length || path[pos++] != '.' || pos == path.Length) return null;
                            typeId = relation.GetRelationId();
                            if (typeId == 0) return null;
                            if (optimized && offset is POffsetInfoType_FbSfb fb)
                            {
                                volatileBase += fb.VolatileSectionOffset;
                                retainBase += fb.RetainSectionOffset;
                            }
                            else if (optimized && offset is POffsetInfoType_FbArray array)
                            {
                                volatileBase += array.VolatileSectionOffset + index * array.VolatileSectionSize;
                                retainBase += array.RetainSectionOffset + index * array.RetainSectionSize;
                            }
                            else if (index != 0)
                            {
                                var stride = offset switch
                                {
                                    POffsetInfoType_Struct1Dim a => optimized ? a.OptimizedStructSize : a.NonoptimizedStructSize,
                                    POffsetInfoType_StructMDim a => optimized ? a.OptimizedStructSize : a.NonoptimizedStructSize,
                                    POffsetInfoType_FbArray a => a.ClassicSectionSize,
                                    _ => 0u
                                };
                                if (stride == 0) return null;
                                bytes += index * stride;
                            }
                            continue;
                        }

                        if (pos != path.Length) return null;
                        var nameOfType = field.Softdatatype switch
                        {
                            Softdatatype.S7COMMP_SOFTDATATYPE_BOOL or Softdatatype.S7COMMP_SOFTDATATYPE_BBOOL => "BOOL",
                            Softdatatype.S7COMMP_SOFTDATATYPE_BYTE => "BYTE",
                            Softdatatype.S7COMMP_SOFTDATATYPE_USINT => "USINT",
                            _ => null
                        };
                        if (nameOfType == null) return null;
                        var packed = field.Softdatatype == Softdatatype.S7COMMP_SOFTDATATYPE_BOOL ||
                            (!optimized && field.Softdatatype == Softdatatype.S7COMMP_SOFTDATATYPE_BBOOL);
                        var width = packed ? 1 : 8;
                        int bit = 0;
                        if (packed)
                        {
                            var record = (POffsetInfoType.OffsetInfoType)(field.AttributeFlags >> 12);
                            if (record == POffsetInfoType.OffsetInfoType.StructElemStd)
                                bit = field.GetAttributeBitoffset();
                            else if (record == POffsetInfoType.OffsetInfoType.Std)
                                bit = field.GetBoolBitOffset(optimized);
                            else
                                bit = optimized ? field.GetBitoffsetinfoOptimizedBitoffset()
                                    : field.GetBoolBitOffset(optimized: false);
                        }
                        bytes += retain ? retainBase : volatileBase;
                        var bits = bytes * 8 + (uint)bit + index * (uint)width;
                        return new S7CommPlusDbMember(db & 0xFFFF, db, root, field.Softdatatype,
                            nameOfType, optimized, retain, bits, width);
                    }
                }
                catch (OverflowException) { return null; }
            }
            return null;
        }

        private static bool TryMemberName(string path, ref int pos, out string name)
        {
            var quoted = path[pos] == '"';
            if (quoted) pos++;
            var start = pos;
            while (pos < path.Length && path[pos] != '"' &&
                   (quoted || path[pos] != '.' && path[pos] != '[' && path[pos] != ']')) pos++;
            name = path.Substring(start, pos - start);
            return name.Length > 0 && (!quoted || pos < path.Length && path[pos++] == '"');
        }

        private static bool TryDbIndex(PVartypeListElement field, string path, ref int pos, out uint index)
        {
            index = 0;
            if (!field.OffsetInfoType.Is1Dim() && !field.OffsetInfoType.IsMDim()) return true;
            if (pos >= path.Length || path[pos] != '[') return false;
            var end = path.IndexOf(']', ++pos);
            if (end < 0) return false;
            var indices = path.Substring(pos, end - pos).Split(',');
            pos = end + 1;
            var dimensions = GetArrayDeclaration(field);
            if (dimensions.Count != indices.Length) return false;
            for (int i = 0; i < indices.Length; i++)
            {
                if (!int.TryParse(indices[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) return false;
                var normalized = (long)value - dimensions[i].LowerBound;
                var count = dimensions[i].ElementCount;
                if (normalized < 0 || normalized >= count) return false;
                // The innermost dimension of a multidimensional BOOL array has byte padding.
                if (i > 0 && i == indices.Length - 1 &&
                    field.Softdatatype is Softdatatype.S7COMMP_SOFTDATATYPE_BOOL or Softdatatype.S7COMMP_SOFTDATATYPE_BBOOL)
                    count = checked((count + 7) & ~7u);
                index = checked(index * count + (uint)normalized);
            }
            return true;
        }
    }
}
