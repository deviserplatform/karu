namespace Karu.Metamodel;

/// <summary>Whether Karu owns an entity's table (managed: derived names, platform id and deletedAt, Karu DDL) or only
/// reads and writes a table that already exists (mapped: names, key and delete strategy from the storage file).</summary>
public enum StorageMode { Managed, Mapped }

/// <summary>How a mapped entity's key gets its value on insert. All but <see cref="None"/> leave the key out of the
/// INSERT (<see cref="Sequence"/> fills it with <c>nextval</c>).</summary>
public enum KeyGeneration { Identity, Default, None, Sequence }

/// <summary>How a record stops being live: <see cref="Platform"/> is the managed <c>deleted_at</c> column; the others are
/// the strategies of a mapped entity.</summary>
public enum SoftDeleteKind { Platform, None, Timestamp, Flag }

/// <summary>What deleting a record does: set the soft-delete marker, remove the row, or nothing (refused).</summary>
public enum DeleteMode { Soft, Hard, Disabled }

/// <summary>A soft-delete strategy: <paramref name="Column"/> is null for <see cref="SoftDeleteKind.None"/>;
/// <paramref name="PhysicalType"/> is the declared storage type of the column (for example <c>timestamp</c>), or null.</summary>
public sealed record SoftDeleteDef(SoftDeleteKind Kind, string? Column = null, string? PhysicalType = null)
{
    /// <summary>The managed strategy: the platform <c>deleted_at</c> timestamp.</summary>
    public static SoftDeleteDef Platform { get; } = new(SoftDeleteKind.Platform, FieldDef.PlatformDeletedAt.Column);

    /// <summary>No soft delete.</summary>
    public static SoftDeleteDef None { get; } = new(SoftDeleteKind.None);

    /// <summary>True when records are marked deleted instead of being removed or kept.</summary>
    public bool IsSoft => Kind is SoftDeleteKind.Platform or SoftDeleteKind.Timestamp or SoftDeleteKind.Flag;
}

/// <summary>The storage properties of an entity (add-storage-mapping design D5). <see cref="Managed"/> is the default and
/// means today's behaviour; a mapped entity's table, key column and field columns are on the entity and its fields.</summary>
/// <param name="Schema">The PostgreSQL schema of a mapped table; null for the connection's current schema.</param>
/// <param name="Sequence">The sequence of <see cref="KeyGeneration.Sequence"/>; null otherwise.</param>
/// <param name="Ignore">Columns of the table that Karu leaves alone.</param>
/// <param name="Dialect">The storage file's <c>dialect</c> (the dialect its physical types are written for), or null.</param>
public sealed record EntityStorage(
    StorageMode Mode, string? Schema, KeyGeneration KeyGeneration, string? Sequence, SoftDeleteDef SoftDelete,
    DeleteMode DeleteMode, bool ReadOnly, IReadOnlyList<string> Ignore, string? Dialect)
{
    /// <summary>Entities without a storage entry: derived names, platform soft delete, writable.</summary>
    public static EntityStorage Managed { get; } = new(StorageMode.Managed, null, KeyGeneration.Identity, null,
        SoftDeleteDef.Platform, DeleteMode.Soft, false, [], null);

    /// <summary>True when the storage mode is <see cref="StorageMode.Mapped"/>.</summary>
    public bool IsMapped => Mode == StorageMode.Mapped;
}
