using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using pote.Config.SqlMigration;

namespace pote.Config.UnitTests.SqlMigration;

[TestFixture]
public class HistoryTimesTests
{
    private const string Id = "037e3e6f-7715-4d49-84ee-1d36338de598";
    private const string GuidName = Id + "_a1c3705f-8054-4fde-9136-4d243b000000";
    private static readonly DateTime Current = Utc("2024-07-01T12:00:00.500");

    [TestCase("20230221104855", "2023-02-21T09:48:55", TestName = "Winter name is one hour earlier in UTC")]
    [TestCase("20230822142755", "2023-08-22T12:27:55", TestName = "Summer name is two hours earlier in UTC")]
    [TestCase("20230822142755_deleted", "2023-08-22T12:27:55", TestName = "Name of a deleted header")]
    [TestCase("20240331023000", "2024-03-31T01:30:00", TestName = "Name in the skipped spring hour does not throw")]
    public void TimeName(string suffix, string expected)
    {
        Assert.AreEqual(new DateTime?[] { Utc(expected) }, Times((Id + "_" + suffix, "2022-12-07T12:00:00")));
    }

    [TestCase("2024-10-27T00:30:00.200", "2024-10-27T00:30:00", TestName = "Repeated hour, first pass (summer time)")]
    [TestCase("2024-10-27T01:30:00.200", "2024-10-27T01:30:00", TestName = "Repeated hour, second pass (standard time)")]
    public void RepeatedHour_FollowsTheNextState(string nextState, string expected)
    {
        var times = HistoryTimes.ReplacedTimes(new[] { (Id + "_20241027023000", (DateTime?)Utc("2024-01-01T00:00:00")) }, Utc(nextState));

        Assert.AreEqual(Utc(expected), times.Single());
    }

    [Test]
    public void RepeatedHour_WithoutNextState_IsStandardTime()
    {
        var times = HistoryTimes.ReplacedTimes(new[] { (Id + "_20241027023000", (DateTime?)Utc("2025-01-01T00:00:00")) }, Utc("2024-01-01T00:00:00"));

        Assert.AreEqual(Utc("2024-10-27T01:30:00"), times.Single());
    }

    [Test]
    public void GuidNames_GetTheTimeOfTheNextState_InAnyFileOrder()
    {
        var times = Times(
            (GuidName, "2022-12-07T12:10:18.612"),
            (Id + "_20230102145531", "2022-12-07T12:13:18.231"),
            (GuidName, "2022-12-07T09:50:47.369"));

        Assert.AreEqual(new DateTime?[]
        {
            Utc("2022-12-07T12:13:18.231"), // replaced by the state with a time name
            Utc("2023-01-02T13:55:31"),
            Utc("2022-12-07T12:10:18.612"), // replaced by the other state with a GUID name
        }, times);
    }

    [Test]
    public void GuidName_LastBeforeTheCurrentState_GetsItsTime()
    {
        Assert.AreEqual(new DateTime?[] { Current }, Times((GuidName, "2022-12-07T12:10:18.612")));
    }

    [Test]
    public void GuidName_WithoutNextState_HasNoSafeValue()
    {
        Assert.AreEqual(new DateTime?[] { null }, Times((GuidName, "2025-01-01T00:00:00")));
    }

    [Test]
    public void GuidNames_WithEqualStateTimes_HaveNoSafeValue()
    {
        Assert.AreEqual(new DateTime?[] { null, null }, Times((GuidName, "2022-12-07T12:10:18"), (GuidName, "2022-12-07T12:10:18")));
    }

    [Test]
    public void UnreadableState_WithTimeName_IsConverted_WithGuidName_HasNoSafeValue()
    {
        Assert.AreEqual(new DateTime?[] { Utc("2023-01-02T13:55:31"), null }, Times((Id + "_20230102145531", null), (GuidName, null)));
    }

    [Test]
    public void AllTimesAreUtc()
    {
        var times = Times((GuidName, "2022-12-07T12:10:18"), (Id + "_20230102145531", "2022-12-07T12:13:18"));

        Assert.IsTrue(times.All(t => t!.Value.Kind == DateTimeKind.Utc));
    }

    [TestCase("{\"CreatedUtc\":\"2023-02-21T09:48:55.04Z\"}", "2023-02-21T09:48:55.04", TestName = "State time with Z")]
    [TestCase("{\"CreatedUtc\":\"2023-08-22T13:56:11.151+02:00\"}", "2023-08-22T11:56:11.151", TestName = "State time with an offset")]
    [TestCase("{\"Name\":\"x\"}", null, TestName = "State without a time")]
    [TestCase("{\"CreatedUtc\":\"0001-01-01T00:00:00Z\"}", null, TestName = "State with the default time")]
    [TestCase("not json", null, TestName = "State that is not JSON")]
    [TestCase("", null, TestName = "Empty state")]
    public void ReadStateUtc(string json, string? expected)
    {
        var actual = HistoryTimes.ReadStateUtc(json);

        Assert.AreEqual(expected == null ? (DateTime?)null : Utc(expected), actual);
        Assert.IsTrue(actual == null || actual.Value.Kind == DateTimeKind.Utc);
    }

    private static IReadOnlyList<DateTime?> Times(params (string FileName, string? StateUtc)[] history) =>
        HistoryTimes.ReplacedTimes(history.Select(h => (h.FileName, h.StateUtc == null ? (DateTime?)null : Utc(h.StateUtc))).ToList(), Current);

    private static DateTime Utc(string value) =>
        DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
