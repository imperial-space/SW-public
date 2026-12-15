using System;
using System.Collections.Generic;
using Robust.Shared.Serialization;
using Content.Shared.Imperial.Medieval.Factions;

namespace Content.Shared.Imperial.Medieval.Calendar;

[Serializable, NetSerializable]
public enum CalendarBoardUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public sealed class CalendarSlotPredictionData
{
    public string Text;
    public List<string> ViewerComponents;

    public CalendarSlotPredictionData(string text, List<string> viewerComponents)
    {
        Text = text;
        ViewerComponents = viewerComponents;
    }
}

[Serializable, NetSerializable]
public sealed class CalendarBoardBoundUserInterfaceState : BoundUserInterfaceState
{
    public Dictionary<int, WantedData> Wanted;
    public List<string> DayDeck;
    public List<string> NightDeck;
    public Dictionary<int, CalendarSlotPredictionData> DayPredictions;
    public Dictionary<int, CalendarSlotPredictionData> NightPredictions;
    public int CurrentCycle;
    public List<AnnouncementData> Announcements;

    public CalendarBoardBoundUserInterfaceState(
        Dictionary<int, WantedData> wanted,
        List<string> dayDeck,
        List<string> nightDeck,
        Dictionary<int, CalendarSlotPredictionData> dayPredictions,
        Dictionary<int, CalendarSlotPredictionData> nightPredictions,
        int currentCycle,
        List<AnnouncementData> announcements)
    {
        Wanted = wanted;
        DayDeck = dayDeck;
        NightDeck = nightDeck;
        DayPredictions = dayPredictions;
        NightPredictions = nightPredictions;
        CurrentCycle = currentCycle;
        Announcements = announcements;
    }
}
