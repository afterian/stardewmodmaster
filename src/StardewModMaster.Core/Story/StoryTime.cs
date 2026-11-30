namespace StardewModMaster.Core.Story;

/// <summary>Date, clock and weather rules for SetDate, SetClock and SetWeather (test API v4).</summary>
public static class StoryTime
{
    public static readonly string[] Seasons = { "spring", "summer", "fall", "winter" };

    /// <summary>The names SetWeather takes (lower case), in order.</summary>
    public static readonly string[] Weathers = { "sun", "rain", "storm", "snow", "wind", "greenrain" };

    /// <summary>0 for spring to 3 for winter. Throws an ArgumentException listing the seasons.</summary>
    public static int SeasonIndex(string season)
    {
        int i = Array.FindIndex(Seasons, s => string.Equals(s, season?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (i < 0)
            throw new ArgumentException($"unknown season '{season}': use {string.Join(", ", Seasons)}", nameof(season));
        return i;
    }

    /// <summary>Checks a date and returns the game's DaysPlayed for it: (year - 1) * 112 + season * 28 + day.</summary>
    public static int DaysPlayed(string season, int day, int year)
    {
        int s = SeasonIndex(season);
        if (day < 1 || day > 28)
            throw new ArgumentException($"day {day} isn't a day of the month: use 1 to 28", nameof(day));
        if (year < 1)
            throw new ArgumentException($"year {year} isn't valid: use 1 or more", nameof(year));
        return (year - 1) * 112 + s * 28 + day;
    }

    /// <summary>True for a game clock time SetClock takes: 600 to 2600 in steps of 10, minutes under 60.</summary>
    public static bool IsValidClock(int time) => time >= 600 && time <= 2600 && time % 10 == 0 && time % 100 < 60;

    public static void CheckClock(int time)
    {
        if (!IsValidClock(time))
            throw new ArgumentException($"{time} isn't a game time: use 600 (6 AM) to 2600 (2 AM) in steps of 10 minutes, like 1350 or 2000", nameof(time));
    }

    /// <summary>Ten-minute steps from one game time to a later one (1200 to 2000 is 48).</summary>
    public static int TenMinuteSteps(int from, int to) => (to / 100 * 60 + to % 100 - (from / 100 * 60 + from % 100)) / 10;

    /// <summary>The weather name as written (lower case), or an ArgumentException listing them.</summary>
    public static string Weather(string weather)
    {
        string w = (weather ?? "").Trim().ToLowerInvariant().Replace(" ", "").Replace("_", "");
        if (w == "sunny")
            w = "sun";
        if (Array.IndexOf(Weathers, w) < 0)
            throw new ArgumentException($"unknown weather '{weather}': use {string.Join(", ", Weathers)}", nameof(weather));
        return w;
    }
}
