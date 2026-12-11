using System.Data.Common;

namespace pote.Config.DataProvider.Interfaces;

/// <summary>How <see cref="IAdminDataProvider.InsertConfiguration"/> writes the header row.</summary>
public enum SaveMode
{
    /// <summary>Legacy last-save-wins upsert (admin UI save). <c>UpdateUtc</c> is taken as sent.</summary>
    Upsert,

    /// <summary>
    /// Update only when the live header still has <see cref="SaveOptions.ExpectedVersion"/>.
    /// The name must not be used by another live header (case-insensitive). <c>UpdateUtc</c> is server time.
    /// </summary>
    ConditionalUpdate,

    /// <summary>
    /// Insert only when no live header has the name (case-insensitive).
    /// <c>CreatedUtc</c> and <c>UpdateUtc</c> are server time.
    /// </summary>
    ConditionalCreate
}

/// <summary>Options of a configuration save. <c>null</c> options mean <see cref="SaveMode.Upsert"/> with no author.</summary>
public class SaveOptions
{
    public SaveMode Mode { get; set; } = SaveMode.Upsert;

    /// <summary>Required for <see cref="SaveMode.ConditionalUpdate"/>; ignored by the other modes.</summary>
    public int? ExpectedVersion { get; set; }

    /// <summary>Written to <c>ConfigurationHeaders.UpdatedBy</c> (null clears it).</summary>
    public string? UpdatedBy { get; set; }

    /// <summary>Written to <c>ConfigurationHeaders.UpdatedByToken</c> (null clears it).</summary>
    public string? UpdatedByToken { get; set; }

    /// <summary>Written to <c>ConfigurationHeaders.ChangeNote</c> (null clears it).</summary>
    public string? ChangeNote { get; set; }

    /// <summary>
    /// Runs inside the save transaction right after the configuration write lock is taken,
    /// before the history snapshot and any write of this save. An exception rolls the save back.
    /// </summary>
    public Func<DbConnection, DbTransaction, CancellationToken, Task>? BeforeWrite { get; set; }

    /// <summary>
    /// Runs inside the save transaction after the header and its sections are written, before
    /// the commit. An exception rolls the save back.
    /// </summary>
    public Func<DbConnection, DbTransaction, CancellationToken, Task>? AfterWrite { get; set; }
}
