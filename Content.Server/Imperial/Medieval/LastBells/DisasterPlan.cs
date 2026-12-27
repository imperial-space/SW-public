using System.Linq;

namespace Content.Server.Imperial.Medieval.LastBells;

internal enum Disaster
{
    Night,
    Blight,
    Flood,
    Ash,
    Storm,
    Quake,
    Hunt,
    Knell,
}

internal static class DisasterPlan
{
    public static bool Combat(Disaster disaster) => disaster is Disaster.Hunt or Disaster.Knell;

    public static int Waves(Disaster disaster) => disaster switch
    {
        Disaster.Quake or Disaster.Knell => 3,
        _ => int.MaxValue,
    };

    public static int Period(Disaster disaster) => disaster switch
    {
        Disaster.Flood or Disaster.Blight => 240,
        Disaster.Storm or Disaster.Knell => 120,
        _ => 180,
    };

    public static int Duration(Disaster disaster) => disaster switch
    {
        Disaster.Night => 40,
        Disaster.Blight => 240,
        Disaster.Flood => 150,
        Disaster.Ash => 25,
        Disaster.Storm => 30,
        Disaster.Quake => 45,
        _ => 90,
    };

    // Choose a compatible set before assigning sites. Never strand a restricted hazard
    // by spending its only viable site on a less restrictive one.
    public static Disaster[] Choose(Random random, int population, bool water, bool crops, bool invasion,
        IReadOnlySet<Disaster> omens, IReadOnlySet<Disaster> previous)
    {
        var pool = Enum.GetValues<Disaster>().Where(d =>
            (water || d != Disaster.Flood) && (crops || d != Disaster.Blight) &&
            (!invasion || d != Disaster.Knell)).ToArray();
        var count = population >= 40 ? 3 : 2;
        double total = 0;
        Disaster[] selected = [];
        for (var mask = 1; mask < 1 << pool.Length; mask++)
        {
            if (System.Numerics.BitOperations.PopCount((uint) mask) != count)
                continue;
            var set = pool.Where((_, i) => (mask & 1 << i) != 0).ToArray();
            if (set.Contains(Disaster.Flood) && set.Contains(Disaster.Quake) ||
                set.Contains(Disaster.Night) && set.Contains(Disaster.Ash) ||
                set.Contains(Disaster.Hunt) && set.Contains(Disaster.Knell) || set.All(Combat))
                continue;
            double weight = 1;
            foreach (var d in set)
                weight *= (omens.Contains(d) ? 2 : 1) * (previous.Contains(d) ? 0.5 : 1);
            total += weight;
            if (random.NextDouble() * total < weight)
                selected = set;
        }

        random.Shuffle(selected);
        return selected;
    }
}
