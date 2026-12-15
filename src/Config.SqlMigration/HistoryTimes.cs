using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;

namespace pote.Config.SqlMigration;

/// <summary>
/// When each history state of a header was replaced. The same rule as <c>24_FixMigratedHistoryTimes.sql</c>: the
/// file name has Danish local time, or a GUID (older files). The client set the header's <c>CreatedUtc</c> to "now"
/// at each save, so the next state of the header tells when a state was replaced.
/// </summary>
public static class HistoryTimes
{
    // The server of the file provider had Danish time. This is the Windows name of the Copenhagen zone, as in the script.
    private static readonly TimeZoneInfo Danish = TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");

    /// <summary>
    /// The replaced time (UTC) of each history file of one header, in the order of <paramref name="history"/>;
    /// <c>null</c> when there is no safe value.
    /// </summary>
    /// <param name="history">File names without extension, with the header <c>CreatedUtc</c> in the file (<c>null</c>: not readable).</param>
    /// <param name="currentStateUtc">The header <c>CreatedUtc</c> in the header's current file.</param>
    public static IReadOnlyList<DateTime?> ReplacedTimes(IReadOnlyList<(string FileName, DateTime? StateUtc)> history, DateTime? currentStateUtc)
    {
        var stateTimes = history.Select(h => h.StateUtc).Append(currentStateUtc).OfType<DateTime>().ToList();
        return history.Select(h => ReplacedTime(h.FileName, h.StateUtc, stateTimes)).ToList();
    }

    /// <summary>
    /// The header's own <c>CreatedUtc</c> (UTC) in a configuration file: the time of the save that made this state.
    /// <c>null</c> when the file has none.
    /// </summary>
    public static DateTime? ReadStateUtc(string json)
    {
        try
        {
            var settings = new JsonSerializerSettings { DateTimeZoneHandling = DateTimeZoneHandling.Utc };
            var createdUtc = JsonConvert.DeserializeObject<StateTime>(json, settings)?.CreatedUtc;
            return createdUtc == default(DateTime) ? null : createdUtc;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static DateTime? ReplacedTime(string fileName, DateTime? stateUtc, List<DateTime> stateTimes)
    {
        DateTime? next = stateTimes.Where(t => t > stateUtc).Select(t => (DateTime?)t).Min();

        // {id}_{yyyyMMddHHmmss} or {id}_{yyyyMMddHHmmss}_deleted
        var parts = fileName.Split('_');
        if (parts.Length >= 2 && DateTime.TryParseExact(parts[1], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return ToUtc(local, next);

        // {id}_{guid}: with two equal state times it is not known which of them the next state replaced.
        return stateTimes.Count(t => t == stateUtc) == 1 ? next : null;
    }

    /// <summary>Danish time to UTC. In the repeated autumn hour the next state decides between the two times.</summary>
    private static DateTime ToUtc(DateTime local, DateTime? next)
    {
        if (next != null && Danish.IsAmbiguousTime(local))
            return Danish.GetAmbiguousTimeOffsets(local).Select(o => Utc(local, o)).MinBy(t => (t - next.Value).Duration());

        // GetUtcOffset does not throw for a time in the skipped spring hour.
        return Utc(local, Danish.GetUtcOffset(local));
    }

    private static DateTime Utc(DateTime local, TimeSpan offset) => DateTime.SpecifyKind(local - offset, DateTimeKind.Utc);

    // Not ConfigurationHeader: it has a default CreatedUtc, so a file without a time would look like it has one.
    private sealed class StateTime
    {
        public DateTime? CreatedUtc { get; set; }
    }
}
