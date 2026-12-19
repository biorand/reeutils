using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using IntelOrca.Biohazard.REE.Extensions;

namespace IntelOrca.Biohazard.REE.Rsz
{
    public class RszFile(ReadOnlyMemory<byte> data)
    {
        private const uint MAGIC = 0x005A5352;

        public ReadOnlyMemory<byte> Data => data;

        private RszHeader Header => new RszHeader(data);
        private ReadOnlySpan<RszInstanceId> ObjectInstanceIds => data.Get<RszInstanceId>(Header.Size, (int)Header.ObjectCount);
        private ReadOnlySpan<RszInstanceInfo> InstanceInfoList => data.Get<RszInstanceInfo>(Header.InstanceOffset, Header.InstanceCount);
        internal ReadOnlySpan<UserDataInfo> UserDataInfoList => Version < 16
            ? throw new InvalidOperationException()
            : data.Get<UserDataInfo>(Header.UserDataOffset, Header.UserDataCount);
        internal ReadOnlySpan<EmbeddedUserDataInfo> EmbeddedUserDataInfoList => Version >= 16
            ? throw new InvalidOperationException()
            : data.Get<EmbeddedUserDataInfo>(Header.UserDataOffset, Header.UserDataCount);
        // RE2 (RSZ v8) scn/pfb files store user data as v15-style embedded RSZ blobs even though
        // the RSZ version itself is 8; the userdata table entry size identifies the layout.
        private bool IsEmbeddedUserDataTableLayout()
        {
            if (Version >= 16 || Header.UserDataOffset == 0)
                return Version < 16;
            // Embedded entries are 24 bytes wide and packed between the userdata table and
            // the instance data section; path-style entries are 16 bytes wide.
            var tableSize = Header.DataOffset - Header.UserDataOffset;
            if (tableSize < 0 || tableSize % 24 != 0)
                return false;
            if (tableSize / 24 == Header.UserDataCount)
                return true;
            if (tableSize % 16 == 0 && tableSize / 16 == Header.UserDataCount)
                return false;
            return tableSize / 24 >= Header.UserDataCount;
        }
        private ReadOnlySpan<byte> InstanceData => data.Slice((int)Header.DataOffset).Span;

        internal int Version => (int)Header.Version;

        /// <summary>
        /// Bytes of leading zero padding between the object-id list and the instance-info table.
        /// A few vanilla RE2 (RSZ v8) template files 16-align that table; nothing in the format
        /// predicts which, so a rebuild replays this captured run. 0 for the common case.
        /// </summary>
        public int InstanceListPad
        {
            get
            {
                var natural = Header.Size + (long)Header.ObjectCount * 4;
                var pad = (long)Header.InstanceOffset - natural;
                return pad > 0 && pad < 16 ? (int)pad : 0;
            }
        }

        public int InstanceCount => InstanceInfoList.Length;

        public int UserDataCount => (int)Header.UserDataCount;

        internal ImmutableArray<string> UserDataInfoPaths
        {
            get
            {
                if (Version < 16)
                    throw new InvalidOperationException();

                var result = ImmutableArray.CreateBuilder<string>();
                var userDataInfoList = UserDataInfoList;
                for (var i = 0; i < userDataInfoList.Length; i++)
                {
                    result.Add(GetString(userDataInfoList[i].PathOffset));
                }
                return result.ToImmutable();
            }
        }

        private ImmutableArray<RszFile> EmbeddedRszList
        {
            get
            {
                var result = ImmutableArray.CreateBuilder<RszFile>();
                foreach (var userData in data.Get<EmbeddedUserDataInfo>(Header.UserDataOffset, Header.UserDataCount))
                {
                    result.Add(new RszFile(Data.Slice((int)userData.Offset, (int)userData.Size)));
                }
                return result.ToImmutable();
            }
        }

        private string GetString(ulong offset)
        {
            if (offset != 0)
            {
                var span = MemoryMarshal.Cast<byte, char>(Data.Slice((int)offset).Span);
                for (var i = 0; i < span.Length; i++)
                {
                    if (span[i] == '\0')
                    {
                        return new string(span.Slice(0, i).ToArray());
                    }
                }
            }
            return string.Empty;
        }

        public ImmutableArray<RszInstance> ReadInstanceList(RszTypeRepository repository)
        {
            var instanceInfoList = InstanceInfoList;
            var result = ReadUnresolvedInstanceList(repository);

            // Resolve object/user data references so every reference to an instance resolves to the
            // SAME canonical node (memoized), keeping shared objects a single instance on rebuild.
            // The two engine eras need different traversal and are gated by RSZ version:
            //   * v<16 (RE2 non-RT): the de-duplicating builder is sensitive to node identity, so
            //     resolve through Visit (whose unchanged fast-path keeps identity stable) and mark
            //     each instance before recursing so cyclic references terminate.
            //   * v>=16 (RE4/RE9+): rebuild each container's children directly.
            if (Version < 16)
            {
                var resolved = new Dictionary<int, IRszNode>();

                // Count how often each instance is referenced (object list entries plus Object /
                // UserData fields) so genuinely shared ones can be marked for the builder.
                var referenceCounts = new int[result.Count];
                foreach (var objectId in ObjectInstanceIds)
                {
                    if (objectId.Index >= 0 && objectId.Index < referenceCounts.Length)
                        referenceCounts[objectId.Index]++;
                }

                for (var i = 0; i < instanceInfoList.Length; i++)
                {
                    Resolve(i);
                }

                for (var i = 0; i < referenceCounts.Length; i++)
                {
                    if (referenceCounts[i] > 1)
                        RszSharedNodes.Mark(result[i].Value);
                }

                return result.ToImmutable();

                IRszNode Resolve(int index)
                {
                    if (resolved.TryGetValue(index, out var cached))
                        return cached;

                    var node = result[index].Value;
                    // Mark before recursing so cyclic references cannot recurse forever. If a
                    // back-edge resolves to this node while it is still being visited, it gets
                    // the pre-visit identity; the unchanged fast-path in Visit guarantees that
                    // identity is kept whenever no descendant of this node actually changed,
                    // so pre-visit and post-visit identities converge.
                    resolved[index] = node;

                    if (node is IRszNodeContainer container)
                    {
                        node = container.Visit(child =>
                        {
                            if (child is RszValueNode valueNode)
                            {
                                if (valueNode.Type == RszFieldType.Object)
                                {
                                    var instanceId = valueNode.AsInt32();
                                    if (instanceId >= 0 && instanceId < result.Count)
                                    {
                                        referenceCounts[instanceId]++;
                                        return Resolve(instanceId);
                                    }
                                    return new RszNullNode();
                                }
                                else if (valueNode.Type == RszFieldType.UserData)
                                {
                                    var instanceId = valueNode.AsInt32();
                                    if (instanceId == 0) return new RszUserDataNode();

                                    if (instanceId > 0 && instanceId < result.Count)
                                    {
                                        referenceCounts[instanceId]++;
                                        return Resolve(instanceId);
                                    }
                                    return new RszUserDataNode();
                                }
                            }
                            return child;
                        });
                        resolved[index] = node;
                        result[index] = new RszInstance(result[index].Id, node);
                    }

                    return node;
                }
            }
            else
            {
                // Resolve object/user data references. References must point at the same canonical
                // node for each instance (memoized) so that sharing is preserved: a prefab object
                // that is both referenced from a component and listed in the RSZ object list stays a
                // single instance when serialized again.
                var resolvedCache = new Dictionary<int, IRszNode>();
                for (var i = 0; i < instanceInfoList.Length; i++)
                {
                    result[i] = new RszInstance(result[i].Id, ResolveInstance(i));
                }

                return result.ToImmutable();

                IRszNode ResolveInstance(int instanceId)
                {
                    if (resolvedCache.TryGetValue(instanceId, out var cached))
                    {
                        return cached;
                    }

                    var res = Resolve(result[instanceId].Value);
                    resolvedCache[instanceId] = res;
                    return res;
                }

                IRszNode Resolve(IRszNode node)
                {
                    if (node is RszValueNode valueNode)
                    {
                        if (valueNode.Type == RszFieldType.Object)
                        {
                            var instanceId = valueNode.AsInt32();
                            if (instanceId >= 0 && instanceId < result.Count)
                            {
                                return ResolveInstance(instanceId);
                            }
                            return new RszNullNode();
                        }
                        else if (valueNode.Type == RszFieldType.UserData)
                        {
                            var instanceId = valueNode.AsInt32();
                            if (instanceId == 0) return new RszUserDataNode();

                            if (instanceId > 0 && instanceId < result.Count)
                            {
                                return ResolveInstance(instanceId);
                            }
                            return new RszUserDataNode();
                        }
                    }
                    else if (node is IRszNodeContainer container)
                    {
                        var children = container.Children.ToBuilder();
                        for (var i = 0; i < children.Count; i++)
                        {
                            children[i] = Resolve(children[i]);
                        }
                        return container.WithChildren(children.ToImmutable());
                    }
                    return node;
                }
            }
        }

        private ImmutableArray<RszInstance>.Builder ReadUnresolvedInstanceList(RszTypeRepository repository)
        {
            var instanceInfoList = InstanceInfoList;
            var instanceRszTypes = new RszType[instanceInfoList.Length];
            for (var i = 0; i < instanceRszTypes.Length; i++)
            {
                var rszTypeId = instanceInfoList[i].TypeId;
                instanceRszTypes[i] = repository.FromId(rszTypeId)
                    ?? throw new Exception($"Type ID {rszTypeId} (0x{rszTypeId:x8}, CRC 0x{instanceInfoList[i].Crc:x8}) of instance {i} not found in the RSZ type database");
            }


            var result = ImmutableArray.CreateBuilder<RszInstance>();
            result.Count = instanceInfoList.Length;

            if (Version < 16 || (Version == 8 && IsEmbeddedUserDataTableLayout()))
            {
                var userDataInfoList = data.Get<EmbeddedUserDataInfo>(Header.UserDataOffset, Header.UserDataCount);
                for (var i = 0; i < userDataInfoList.Length; i++)
                {
                    var instanceIndex = userDataInfoList[i].InstanceId;
                    if (instanceIndex >= 0 && instanceIndex < result.Count)
                    {
                        var rszType = instanceRszTypes[instanceIndex];
                        var rszFile = new RszFile(Data.Slice((int)userDataInfoList[i].Offset, (int)userDataInfoList[i].Size));
                        result[instanceIndex] = new RszInstance(
                            new RszInstanceId(instanceIndex),
                            new RszEmbeddedUserValueNode(rszType, (int)userDataInfoList[i].JsonPathHash, rszFile));
                    }
                }
            }
            else
            {
                var userDataInfoList = UserDataInfoList;
                for (var i = 0; i < userDataInfoList.Length; i++)
                {
                    var instanceIndex = userDataInfoList[i].InstanceId;
                    if (instanceIndex >= 0 && instanceIndex < result.Count)
                    {
                        var rszType = instanceRszTypes[instanceIndex];
                        var path = GetString(userDataInfoList[i].PathOffset);
                        result[instanceIndex] = new RszInstance(new RszInstanceId(instanceIndex), new RszUserDataNode(rszType, path));
                    }
                }
            }

            var rszDataReader = new RszDataReader(repository, new SpanReader(InstanceData));
            for (var i = 0; i < instanceInfoList.Length; i++)
            {
                if (i < result.Count && result[i].Id.Index != 0)
                    continue;

                var rszType = instanceRszTypes[i];

                try
                {
                    var rszValue = rszType.Id == 0 ? new RszNullNode() : (IRszNode)rszDataReader.ReadStruct(rszType);
                    if (i < result.Count)
                    {
                        result[i] = new RszInstance(new RszInstanceId(i), rszValue);
                    }
                }
                catch (Exception e)
                {
                    // Instances are packed back to back, so a misread earlier instance only
                    // fails once a later one reads garbage. Name any instance read so far whose
                    // layout CRC differs from the type database: it is the likely culprit.
                    var message = $"Failed to read instance {i} of type '{rszType.Name}' (id {rszType.Id}) at data offset {rszDataReader.BytesRead}";
                    // User data instances come from the user data table, not instance data, so
                    // they cannot cause the misread.
                    var mismatches = FindTypeCrcMismatches(repository, i + 1)
                        .Where(m => result[m.InstanceId.Index].Value is not (RszUserDataNode or RszEmbeddedUserValueNode))
                        .ToArray();
                    if (mismatches.Length != 0)
                    {
                        const int maxListed = 5;
                        var listed = string.Join("; ", mismatches.Take(maxListed));
                        var more = mismatches.Length > maxListed ? $"; and {mismatches.Length - maxListed} more" : "";
                        message += $". Type layout mismatch: {listed}{more}. The file was probably built for a different game version than the type database (for example a base pak copy that a patch pak supersedes)";
                    }
                    throw new Exception(message, e);
                }
            }

            return result;
        }

        public ImmutableArray<RszObjectNode> ReadObjectList(RszTypeRepository repository)
        {
            var instanceList = ReadInstanceList(repository);
            var objectList = ImmutableArray.CreateBuilder<RszObjectNode>();
            foreach (var instanceId in ObjectInstanceIds)
            {
                if (instanceId.Index >= 0 && instanceId.Index < instanceList.Length && instanceList[instanceId.Index].Value is RszObjectNode objNode)
                {
                    objectList.Add(objNode);
                }
            }
            return objectList.ToImmutable();
        }

        /// <summary>
        /// Indices into the instance list that form the RSZ object list (the engine's scene-graph
        /// entry points).
        /// </summary>
        public int[] ReadObjectInstanceIndices()
        {
            var ids = ObjectInstanceIds;
            var result = new List<int>();
            for (var i = 0; i < ids.Length; i++)
            {
                if (ids[i].Index >= 0)
                    result.Add(ids[i].Index);
            }
            return result.ToArray();
        }

        /// <summary>
        /// Diagnostic: ids of instances (index &gt; 0) that are neither in the RSZ object list nor
        /// referenced by any Object/UserData field of another instance. A type dump that mistypes a
        /// pointer field as plain data leaves its children unreferenced, which corrupts rebuilt files.
        /// </summary>
        public ImmutableArray<RszInstanceId> FindUnreferencedInstances(RszTypeRepository repository)
        {
            var instances = ReadUnresolvedInstanceList(repository);
            var referenced = new HashSet<int>(ReadObjectInstanceIndices());
            for (var i = 0; i < instances.Count; i++)
            {
                MarkReferences(i, instances[i].Value);
            }

            var result = ImmutableArray.CreateBuilder<RszInstanceId>();
            for (var i = 1; i < instances.Count; i++)
            {
                if (!referenced.Contains(i))
                {
                    result.Add(new RszInstanceId(i));
                }
            }
            return result.ToImmutable();

            void MarkReferences(int owner, IRszNode node)
            {
                if (node is RszValueNode valueNode)
                {
                    if (valueNode.Type == RszFieldType.Object || valueNode.Type == RszFieldType.UserData)
                    {
                        var instanceId = valueNode.AsInt32();
                        if (instanceId != owner)
                            referenced.Add(instanceId);
                    }
                }
                else if (node is IRszNodeContainer container)
                {
                    foreach (var child in container.Children)
                    {
                        MarkReferences(owner, child);
                    }
                }
            }
        }

        /// <summary>
        /// Finds instances whose type CRC in the file differs from the type repository's CRC for the
        /// same type id, i.e. instances written with a different field layout than the repository
        /// describes. Instances whose type id is not in the repository are not reported.
        /// </summary>
        public ImmutableArray<RszTypeCrcMismatch> FindTypeCrcMismatches(RszTypeRepository repository)
            => FindTypeCrcMismatches(repository, InstanceCount);

        private ImmutableArray<RszTypeCrcMismatch> FindTypeCrcMismatches(RszTypeRepository repository, int count)
        {
            var instanceInfoList = InstanceInfoList;
            var result = ImmutableArray.CreateBuilder<RszTypeCrcMismatch>();
            for (var i = 1; i < Math.Min(count, instanceInfoList.Length); i++)
            {
                var info = instanceInfoList[i];
                if (info.TypeId == 0)
                    continue;

                var type = repository.FromId(info.TypeId);
                if (type != null && type.Crc != info.Crc)
                {
                    result.Add(new RszTypeCrcMismatch(new RszInstanceId(i), type, info.Crc));
                }
            }
            return result.ToImmutable();
        }

        public Builder ToBuilder(RszTypeRepository repository)
        {
            return new Builder(repository, this);
        }

        public class Builder
        {
            public RszTypeRepository Repository { get; }
            public int Version { get; }
            public ImmutableArray<RszObjectNode> Objects { get; set; } = [];
            public long AlignOffset { get; set; }

            /// <summary>Leading zero padding to re-emit before the instance-info table, for the
            /// rare RE2 template files that had it. See <see cref="RszFile.InstanceListPad"/>.</summary>
            public int PreservedInstanceListPad { get; set; }

            // RE2 (v<16): one instance per distinct object node. Later versions: no de-dup.
            private bool _dedupeInstances;
            private readonly Dictionary<IRszNode, RszInstance> _instanceByNode = [];

            public Builder(RszTypeRepository repository, int version)
            {
                Repository = repository;
                Version = version;
            }

            public Builder(RszTypeRepository repository, RszFile instance)
            {
                Repository = repository;
                Version = (int)instance.Header.Version;
                Objects = instance.ReadObjectList(repository);
            }

            public RszFile Build()
            {
                var (instanceList, objectList) = GetInstances();

                var dict = new Dictionary<IRszNode, Queue<RszInstanceId>>();
                foreach (var instance in instanceList)
                {
                    if (instance.Value is RszNullNode)
                        continue;
                    if (!dict.TryGetValue(instance.Value, out var q))
                    {
                        q = new Queue<RszInstanceId>();
                        dict.Add(instance.Value, q);
                    }
                    q.Enqueue(instance.Id);
                }
                // v<16 (RE2 non-RT): a shared node owns ONE instance id that every reference reuses,
                // so never consume it (Peek). v>=16: object references consume a distinct instance
                // per occurrence (value-type semantics) - each reference edge created its own
                // instance, so pairing them 1:1 in creation order keeps every instance referenced.
                // User data is always deduped by path, so all its references resolve to the single
                // shared instance via Peek.
                var getInstance = new Func<IRszNode, RszFieldType, RszInstanceId>((node, type) =>
                {
                    var q = dict[node];
                    if (type == RszFieldType.UserData)
                        return q.Peek();
                    if (_dedupeInstances)
                    {
                        // Genuinely shared nodes own one instance. Any other repeat (a clone that
                        // reuses its source's nodes) was given one instance per occurrence.
                        return RszSharedNodes.IsShared(node) || q.Count == 1
                            ? q.Peek()
                            : q.Dequeue();
                    }
                    return q.Dequeue();
                });

                var ms = new MemoryStream();
                var bw = new BinaryWriter(ms);
                var stringPool = new StringPoolBuilder(ms);

                // Reserve space for header
                bw.WriteZeros(Version < 4 ? 32 : 48);

                // Object list
                foreach (var obj in objectList)
                {
                    bw.Write(obj.Id.Index);
                }

                // Instance list
                // A few vanilla RE2 (RSZ v8) template files 16-align the instance-info table; the
                // rest do not, and there is no layout rule that predicts which, so replay the
                // original run of leading padding when it was captured.
                if (Version < 16 && PreservedInstanceListPad > 0)
                    bw.WriteZeros(PreservedInstanceListPad);
                var instanceListOffset = ms.Position;
                foreach (var instance in instanceList)
                {
                    if (instance.Value is RszNullNode)
                    {
                        bw.Write(0);
                        bw.Write(0);
                    }
                    else if (instance.Value is RszUserDataNode userDataNode)
                    {
                        if (userDataNode.IsEmpty)
                        {
                            bw.Write(0);
                            bw.Write(0);
                        }
                        else
                        {
                            if (Version < 16)
                                throw new NotSupportedException();

                            bw.Write(userDataNode.Type.Id);
                            bw.Write(userDataNode.Type.Crc);
                        }
                    }
                    else if (instance.Value is RszEmbeddedUserValueNode embeddedUserValueNode)
                    {
                        if (Version >= 16)
                            throw new NotSupportedException();

                        bw.Write(embeddedUserValueNode.Type.Id);
                        bw.Write(embeddedUserValueNode.Type.Crc);
                    }
                    else
                    {
                        var rszStruct = (RszObjectNode)instance.Value!;
                        bw.Write(rszStruct.Type.Id);
                        bw.Write(rszStruct.Type.Crc);
                    }
                }

                // Userdata
                bw.Align(16, AlignOffset);
                var userDataOffset = ms.Position;
                var userDataCount = 0;

                var embeddedUserData = new List<(RszFile, long)>();
                for (var i = 0; i < instanceList.Length; i++)
                {
                    if (instanceList[i].Value is RszUserDataNode userDataNode)
                    {
                        if (!userDataNode.IsEmpty)
                        {
                            bw.Write(i);
                            bw.Write(userDataNode.Type.Id);
                            stringPool.WriteStringOffset64(userDataNode.Path);
                            userDataCount++;
                        }
                    }
                    else if (instanceList[i].Value is RszEmbeddedUserValueNode embeddedUserValueNode)
                    {
                        if (Version >= 16)
                            throw new NotSupportedException();

                        bw.Write(i);
                        bw.Write(embeddedUserValueNode.Type.Id);
                        bw.Write(embeddedUserValueNode.Hash);
                        bw.Write(embeddedUserValueNode.Embedded.Data.Length);
                        embeddedUserData.Add((embeddedUserValueNode.Embedded, ms.Position));
                        bw.Write(0L);
                        userDataCount++;
                    }
                }

                // String data
                stringPool.WriteStrings();

                // Embedded userdata
                foreach (var (file, markerPos) in embeddedUserData)
                {
                    bw.Align(16, AlignOffset);
                    var embeddedFilePosition = ms.Position;
                    ms.Position = markerPos;
                    bw.Write(embeddedFilePosition);
                    ms.Position = embeddedFilePosition;
                    bw.Write(file.Data.Span);
                }

                // Instance data
                bw.Align(16, AlignOffset);
                var instanceDataOffset = ms.Position;
                var rszDataWriter = new RszDataWriter(ms, getInstance);
                foreach (var instance in instanceList)
                {
                    rszDataWriter.Write(instance.Value!);
                }

                // Header
                ms.Position = 0;
                bw.Write(MAGIC);
                bw.Write(Version);
                bw.Write(Objects.Length);
                bw.Write(instanceList.Length);
                if (Version >= 4)
                {
                    bw.Write(userDataCount);
                    bw.Write(0); // Padding
                }
                bw.Write(instanceListOffset);
                bw.Write(instanceDataOffset);
                bw.Write(userDataOffset);

                return new RszFile(ms.ToArray());
            }

            private (ImmutableArray<RszInstance> Instances, ImmutableArray<RszInstance> Objects) GetInstances()
            {
                var instanceList = ImmutableArray.CreateBuilder<RszInstance>();
                var objectList = ImmutableArray.CreateBuilder<RszInstance>();

                // There is always a NULL instance at 0 (probably to prevent 0 from being used as a reference ID)
                instanceList.Add(new RszInstance(new RszInstanceId(0), new RszNullNode()));

                _dedupeInstances = Version < 16;

                if (_dedupeInstances)
                {
                    // RE2 non-RT (RSZ v<16): de-duplicate shared instances by node identity so a
                    // node referenced from several places serializes back to a single instance.
                    _instanceByNode.Clear();
                    foreach (var obj in Objects)
                    {
                        objectList.Add(CreateInstanceTreeDeduped(obj, instanceList));
                    }
                    return (instanceList.ToImmutable(), objectList.ToImmutable());
                }

                // v>=16 (RE4/RE9+): one instance per Object-reference occurrence.
                // Nodes that were instantiated while expanding the children of another object (i.e. reached
                // through an Object reference), and the instance created for each. A root that is already in
                // this set was reached from the scene graph, so its own entry in the object list reuses that
                // single instance instead of instantiating it a second time. Genuine repeated roots - e.g. two
                // game objects that share the same settings node after a clone - are NOT in this set, so they
                // are still expanded into separate instances, preserving the value-type model.
                var childInstantiated = new HashSet<IRszNode>();
                var instanceByNode = new Dictionary<IRszNode, RszInstance>();

                foreach (var obj in Objects)
                {
                    if (childInstantiated.Contains(obj))
                    {
                        // Already instantiated while expanding a parent: keep it in the object list (so its
                        // GameObjectRef entries are still regenerated) but do not create a second instance.
                        objectList.Add(instanceByNode[obj]);
                    }
                    else
                    {
                        objectList.Add(CreateInstanceTree(obj));
                    }
                }

                return (instanceList.ToImmutable(), objectList.ToImmutable());

                RszInstance CreateInstanceTree(IRszNode node)
                {
                    if (node is RszObjectNode objectNode)
                    {
                        AddInstances(objectNode);
                        return AddInstance(objectNode);
                    }
                    else
                    {
                        throw new NotSupportedException("Non struct node added to object list.");
                    }

                    void AddInstances(RszObjectNode n)
                    {
                        var rszType = n.Type;
                        for (var i = 0; i < rszType.Fields.Length; i++)
                        {
                            var child = n.Children[i];
                            var rszField = rszType.Fields[i];
                            if (rszField.IsArray)
                            {
                                var childArray = (RszArrayNode)child;
                                for (var j = 0; j < childArray.Children.Length; j++)
                                {
                                    if (childArray.Children[j] is RszObjectNode childobjectNode)
                                    {
                                        AddInstances(childobjectNode);
                                        AddInstance(childobjectNode);
                                        childInstantiated.Add(childobjectNode);
                                    }
                                    else if (childArray.Children[j] is RszUserDataNode userDataNode)
                                    {
                                        AddInstance(userDataNode);
                                    }
                                    else if (childArray.Children[j] is RszEmbeddedUserValueNode embeddedUserValueNode)
                                    {
                                        AddInstance(embeddedUserValueNode);
                                    }
                                }
                            }
                            else
                            {
                                if (child is RszObjectNode childobjectNode)
                                {
                                    AddInstances(childobjectNode);
                                    if (rszField.Type == RszFieldType.Object ||
                                        rszField.Type == RszFieldType.UserData)
                                    {
                                        AddInstance(child);
                                        childInstantiated.Add(childobjectNode);
                                    }
                                }
                                else if (child is RszUserDataNode userDataNode)
                                {
                                    AddInstance(userDataNode);
                                }
                                else if (child is RszEmbeddedUserValueNode embeddedUserValueNode)
                                {
                                    AddInstance(embeddedUserValueNode);
                                }
                            }
                        }
                    }

                    RszInstance AddInstance(IRszNode node)
                    {
                        if (node is RszNullNode)
                        {
                            return instanceList[0];
                        }
                        else if (node is RszUserDataNode userDataNode)
                        {
                            if (userDataNode.IsEmpty)
                            {
                                return instanceList[0];
                            }
                            else
                            {
                                // Avoid duplicate user data entries
                                var path = userDataNode.Path;
                                foreach (var b in instanceList)
                                {
                                    if (b.Value is RszUserDataNode otherUserValueNode && otherUserValueNode.Path == userDataNode.Path)
                                    {
                                        if (otherUserValueNode.Type != userDataNode.Type)
                                        {
                                            throw new Exception($"Mismatch of RSZ type for user data: {path}");
                                        }
                                        return b;
                                    }
                                }
                            }
                        }
                        var instance = new RszInstance(new RszInstanceId(instanceList.Count), node);
                        instanceList.Add(instance);
                        instanceByNode[node] = instance;
                        return instance;
                    }
                }
            }

            private RszInstance CreateInstanceTreeDeduped(IRszNode node, ImmutableArray<RszInstance>.Builder builder)
            {
                if (node is RszObjectNode objectNode)
                {
                    if (!AlreadyInstanced(objectNode))
                        AddInstances(objectNode);
                    return AddInstance(objectNode);
                }
                else
                {
                    throw new NotSupportedException("Non struct node added to object list.");
                }

                // A shared node that already has an instance also already has instances for its
                // whole subtree. Walking it again would create duplicates of the descendants that
                // are not themselves shared, leaving orphan instances behind.
                bool AlreadyInstanced(IRszNode n) => RszSharedNodes.IsShared(n) && _instanceByNode.ContainsKey(n);

                void AddInstances(RszObjectNode node)
                {
                    var rszType = node.Type;
                    for (var i = 0; i < rszType.Fields.Length; i++)
                    {
                        var child = node.Children[i];
                        var rszField = rszType.Fields[i];
                        if (rszField.IsArray)
                        {
                            var childArray = (RszArrayNode)child;
                            for (var j = 0; j < childArray.Children.Length; j++)
                            {
                                // Struct-typed arrays hold inline nested structs which are part of
                                // the parent's instance data, not standalone instances.
                                if (rszField.Type != RszFieldType.Object &&
                                    rszField.Type != RszFieldType.UserData)
                                {
                                    continue;
                                }

                                if (childArray.Children[j] is RszObjectNode childobjectNode)
                                {
                                    if (!AlreadyInstanced(childobjectNode))
                                        AddInstances(childobjectNode);
                                    AddInstance(childobjectNode);
                                }
                                else if (childArray.Children[j] is RszUserDataNode userDataNode)
                                {
                                    AddInstance(userDataNode);
                                }
                                else if (childArray.Children[j] is RszEmbeddedUserValueNode embeddedUserValueNode)
                                {
                                    AddInstance(embeddedUserValueNode);
                                }
                            }
                        }
                        else
                        {
                            if (child is RszObjectNode childobjectNode)
                            {
                                if (!AlreadyInstanced(childobjectNode))
                                    AddInstances(childobjectNode);
                                if (rszField.Type == RszFieldType.Object ||
                                    rszField.Type == RszFieldType.UserData)
                                {
                                    AddInstance(child);
                                }
                            }
                            else if (child is RszUserDataNode userDataNode)
                            {
                                AddInstance(userDataNode);
                            }
                            else if (child is RszEmbeddedUserValueNode embeddedUserValueNode)
                            {
                                AddInstance(embeddedUserValueNode);
                            }
                        }
                    }
                }

                RszInstance AddInstance(IRszNode node)
                {
                    if (node is RszNullNode)
                    {
                        return builder[0];
                    }

                    // RE2 scn/pfb (RSZ v8) files share one instance for every reference to the
                    // same object (e.g. post-effect params shared across filter settings), so
                    // de-duplicate by node identity, but only the nodes the source actually shared
                    // (see RszSharedNodes). Nodes are immutable, so a cloned game object reuses its
                    // source's component nodes; those must still get instances of their own.
                    // Later engine versions re-emit each reference as a separate instance.
                    var dedupe = _dedupeInstances && !(node is RszUserDataNode) && RszSharedNodes.IsShared(node);
                    if (dedupe)
                    {
                        if (_instanceByNode.TryGetValue(node, out var shared))
                        {
                            return shared;
                        }
                    }

                    if (node is RszUserDataNode userDataNode)
                    {
                        if (userDataNode.IsEmpty)
                        {
                            return builder[0];
                        }
                        else
                        {
                            // Avoid duplicate user data entries
                            var path = userDataNode.Path;
                            foreach (var b in builder)
                            {
                                if (b.Value is RszUserDataNode otherUserValueNode && otherUserValueNode.Path == userDataNode.Path)
                                {
                                    if (otherUserValueNode.Type != userDataNode.Type)
                                    {
                                        throw new Exception($"Mismatch of RSZ type for user data: {path}");
                                    }
                                    return b;
                                }
                            }
                        }
                    }

                    var instance = new RszInstance(new RszInstanceId(builder.Count), node);
                    if (dedupe)
                    {
                        _instanceByNode.Add(node, instance);
                    }
                    builder.Add(instance);
                    return instance;
                }
            }
        }

        [DebuggerDisplay("TypeId = {TypeId,h} Crc = {Crc,h}")]
        [StructLayout(LayoutKind.Sequential)]
        private struct RszInstanceInfo
        {
            public uint TypeId;
            public uint Crc;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct UserDataInfo
        {
            public int InstanceId;
            public uint TypeId;
            public ulong PathOffset;
        }

#pragma warning disable 649
        [StructLayout(LayoutKind.Sequential)]
        internal struct EmbeddedUserDataInfo
        {
            public int InstanceId;
            public uint TypeId;
            public uint JsonPathHash;
            public uint Size;
            public ulong Offset;
        }
#pragma warning restore 649
    }
}
