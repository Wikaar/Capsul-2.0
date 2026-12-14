using System;
using System.Collections.Generic;
using System.Linq;
using WikarIsland.Services.Habits;
using Xunit;

namespace CapsulDock.Tests;

public class HabitAnalyzerTests
{
    private static readonly HabitThresholds Th = new(MinRepeats: 3, MinConfidence: 0.6);

    // 2026-12-04 — пятница
    private static DateTime Friday(int week, int hour, int minute = 0) => new DateTime(2026, 12, 4, hour, minute, 0).AddDays(7 * week);

    private static ActivityEvent Start(DateTime t, string app, string prev = "") => new(t, "start", app, 0, prev);

    [Fact]
    public void Slots_And_Days()
    {
        Assert.Equal(1, HabitAnalyzer.Slot(new DateTime(2026, 12, 4, 8, 0, 0)));
        Assert.Equal(3, HabitAnalyzer.Slot(new DateTime(2026, 12, 4, 19, 0, 0)));
        Assert.Equal(0, HabitAnalyzer.Slot(new DateTime(2026, 12, 4, 23, 30, 0)));
        Assert.Equal(5, HabitAnalyzer.Dow(new DateTime(2026, 12, 4)));
        Assert.Equal(7, HabitAnalyzer.Dow(new DateTime(2026, 12, 6)));
        Assert.Equal("Пятница, вечер", HabitAnalyzer.DayTitle(5, 3));
        Assert.Equal("в пятницу вечером", HabitAnalyzer.DayWhen(5, 3));
        Assert.True(HabitAnalyzer.DayMatches(HabitAnalyzer.Weekdays, 3));
        Assert.False(HabitAnalyzer.DayMatches(HabitAnalyzer.Weekend, 3));
    }

    [Fact]
    public void FridayEvening_ThreeWeeks_IsHabit()
    {
        var events = new List<ActivityEvent>();
        for (int w = 0; w < 3; w++)
        {
            events.Add(Start(Friday(w, 19), "valheim"));
            events.Add(Start(Friday(w, 19, 2), "discord"));
        }
        List<HabitPattern> found = HabitAnalyzer.Analyze(events, Array.Empty<StatRow>(), Th);
        HabitPattern time = Assert.Single(found, p => p.Type == "time");
        Assert.Equal(5, time.Day);
        Assert.Equal(3, time.Slot);
        Assert.Equal(new[] { "discord", "valheim" }, time.Apps.OrderBy(a => a));
        Assert.Equal(1.0, time.Confidence);
        Assert.Equal(3, time.Support);
    }

    [Fact]
    public void TooFewRepeats_NoHabit()
    {
        var events = new List<ActivityEvent> { Start(Friday(0, 19), "valheim"), Start(Friday(1, 19), "valheim") };
        Assert.DoesNotContain(HabitAnalyzer.Analyze(events, Array.Empty<StatRow>(), Th), p => p.Type == "time");
    }

    [Fact]
    public void LowConfidence_NoHabit()
    {
        // 5 пятничных вечеров с активностью, Valheim — только в 2 из них (40 %)
        var events = new List<ActivityEvent>();
        for (int w = 0; w < 5; w++) events.Add(Start(Friday(w, 18), "chrome"));
        events.Add(Start(Friday(0, 20), "valheim"));
        events.Add(Start(Friday(1, 20), "valheim"));
        List<HabitPattern> found = HabitAnalyzer.Analyze(events, Array.Empty<StatRow>(), Th);
        HabitPattern time = Assert.Single(found, p => p.Type == "time" && p.Day == 5);
        Assert.Equal(new[] { "chrome" }, time.Apps);
        // с порогом 30 % Valheim проходит
        var loose = new HabitThresholds(MinRepeats: 2, MinConfidence: 0.3);
        Assert.Contains("valheim", HabitAnalyzer.Analyze(events, Array.Empty<StatRow>(), loose).Single(p => p.Type == "time" && p.Day == 5).Apps);
    }

    [Fact]
    public void Weekdays_Group_WhenNoSingleDayHasEnough()
    {
        // Telegram каждое утро по будням одну неделю: ни один день не набрал 3 повтора, а будни — 5
        var events = new List<ActivityEvent>();
        for (int d = 0; d < 5; d++) events.Add(Start(new DateTime(2026, 11, 30, 8, 0, 0).AddDays(d), "telegram"));
        HabitPattern p = Assert.Single(HabitAnalyzer.Analyze(events, Array.Empty<StatRow>(), Th), x => x.Type == "time");
        Assert.Equal(HabitAnalyzer.Weekdays, p.Day);
        Assert.Equal(1, p.Slot);
    }

    [Fact]
    public void Chain_AfterSteamDiscord()
    {
        var events = new List<ActivityEvent>();
        for (int i = 0; i < 4; i++)
        {
            DateTime t = new DateTime(2026, 12, 1, 12, 0, 0).AddDays(i);
            events.Add(Start(t, "steam"));
            events.Add(Start(t.AddMinutes(1), "discord", prev: "steam"));
        }
        HabitPattern chain = Assert.Single(HabitAnalyzer.Analyze(events, Array.Empty<StatRow>(), Th), p => p.Type == "chain");
        Assert.Equal("steam", chain.After);
        Assert.Equal(new[] { "discord" }, chain.Apps);
        Assert.Equal(1.0, chain.Confidence);
    }

    [Fact]
    public void Chain_LowConfidence_Ignored()
    {
        var events = new List<ActivityEvent>();
        for (int i = 0; i < 10; i++) events.Add(Start(new DateTime(2026, 12, 1, 12, 0, 0).AddDays(i), "steam"));
        for (int i = 0; i < 3; i++) events.Add(Start(new DateTime(2026, 12, 1, 12, 5, 0).AddDays(i), "discord", "steam"));
        Assert.DoesNotContain(HabitAnalyzer.Analyze(events, Array.Empty<StatRow>(), Th), p => p.Type == "chain");
    }

    [Fact]
    public void VoiceCommands_ByTime()
    {
        var events = new List<ActivityEvent>();
        for (int w = 0; w < 3; w++) events.Add(new ActivityEvent(Friday(w, 9), "voice", "включи музыку"));
        HabitPattern v = Assert.Single(HabitAnalyzer.Analyze(events, Array.Empty<StatRow>(), Th), p => p.Type == "voice");
        Assert.Equal("включи музыку", v.Apps[0]);
        Assert.Equal(1, v.Slot);
    }

    [Fact]
    public void Rollup_Then_Analyze_SameResult()
    {
        var events = new List<ActivityEvent>();
        for (int w = 0; w < 4; w++)
        {
            events.Add(Start(Friday(w, 19), "valheim"));
            events.Add(Start(Friday(w, 19, 2), "discord", "valheim"));
        }
        var direct = HabitAnalyzer.Analyze(events, Array.Empty<StatRow>(), Th).Select(p => p.Key).OrderBy(k => k).ToList();
        // две старые недели свёрнуты, две — свежие
        var old = events.Where(e => e.Time < Friday(2, 0)).ToList();
        var fresh = events.Except(old).ToList();
        var rolled = HabitAnalyzer.Analyze(fresh, HabitAnalyzer.Rollup(old), Th).Select(p => p.Key).OrderBy(k => k).ToList();
        Assert.Equal(direct, rolled);
        Assert.Contains("chain|valheim|discord", direct);
    }

    [Fact]
    public void Merge_AddsCounts()
    {
        var a = new[] { new StatRow(5, 3, "#start", "valheim", "", 2, 3, 0) };
        var b = new[] { new StatRow(5, 3, "#start", "valheim", "", 1, 1, 0) };
        StatRow r = Assert.Single(HabitAnalyzer.Merge(a, b));
        Assert.Equal(3, r.Days);
        Assert.Equal(4, r.Count);
    }

    [Fact]
    public void Rejects_LowerWeight_ThreeInARowDisable()
    {
        var p = new HabitPattern("time|5|3", "time", 5, 3, "", new[] { "valheim" }, 0.9, 5);
        var s = new HabitState { Key = p.Key };
        Assert.True(HabitAnalyzer.CanSuggest(p, s, Th));
        s.Reject();
        Assert.Equal(0.75, s.Weight);
        Assert.False(HabitAnalyzer.CanSuggest(p, s, Th) && HabitAnalyzer.Score(p, s) > 0.9);
        s.Reject();
        Assert.False(s.Disabled);
        Assert.False(HabitAnalyzer.CanSuggest(p, s, Th)); // 0.9 × 0.5 < 0.6
        s.Reject();
        Assert.True(s.Disabled);
    }

    [Fact]
    public void Accept_ResetsStreak()
    {
        var s = new HabitState();
        s.Reject();
        s.Reject();
        s.Accept();
        s.Reject();
        Assert.False(s.Disabled);
        Assert.Equal(1, s.RejectStreak);
    }

    [Fact]
    public void ForNow_PrefersSpecificDay()
    {
        var specific = new HabitPattern("time|5|3", "time", 5, 3, "", new[] { "valheim" }, 0.7, 3);
        var every = new HabitPattern("time|0|3", "time", 0, 3, "", new[] { "chrome" }, 0.9, 10);
        var other = new HabitPattern("time|1|3", "time", 1, 3, "", new[] { "word" }, 0.9, 10);
        var now = HabitAnalyzer.ForNow(new[] { every, other, specific }, new DateTime(2026, 12, 4, 20, 0, 0));
        Assert.Equal(new[] { specific, every }, now);
    }
}
