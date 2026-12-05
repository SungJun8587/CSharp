using System;
using System.Security.Cryptography;
using System.Text.Json;
using Game.ZoneCommon;

namespace Game.Persistence;

/// <summary>Version 1: full snapshot JSON, including public fields and ordered lists.
/// Do not change the snapshot schema or serializer contract without a new hash version.
/// Unlike the wire encoder, this does not truncate over-limit fields.</summary>
public static class FinalSaveReceiptHash
{
    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true };

    public static byte[] Compute(PlayerState state, Guid transferId)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.CharId == 0 || state.OwnershipEpoch == 0 || state.SaveRevision == 0 || state.Interim || transferId == Guid.Empty)
            throw new ArgumentException("Invalid final snapshot.");
        return SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Version = 1, TransferId = transferId, State = state }, Options));
    }
}
