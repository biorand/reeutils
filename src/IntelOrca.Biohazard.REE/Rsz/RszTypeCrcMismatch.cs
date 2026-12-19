namespace IntelOrca.Biohazard.REE.Rsz
{
    /// <summary>
    /// An RSZ instance whose type CRC in the file differs from the CRC of the same type id in the
    /// type repository. The CRC changes whenever a type's field layout changes, so a mismatch means
    /// the instance was written with a different layout than the repository describes (typically a
    /// file built for a different game version, such as a base pak copy superseded by a patch pak).
    /// </summary>
    public readonly struct RszTypeCrcMismatch(RszInstanceId instanceId, RszType type, uint fileCrc)
    {
        public RszInstanceId InstanceId => instanceId;
        public RszType Type => type;
        public uint FileCrc => fileCrc;
        public uint RepositoryCrc => type.Crc;

        public override string ToString() =>
            $"instance {instanceId.Index} of type '{type.Name}' (id 0x{type.Id:x8}) has CRC 0x{fileCrc:x8}, type database has 0x{type.Crc:x8}";
    }
}
