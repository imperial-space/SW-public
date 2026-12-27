namespace Content.Shared.Imperial.Medieval.LastBells;

public static class UndercityPlan
{
    // a/c pressure controls, b lift, d seedbed. The two lines of chalk bound the inner chamber.
    public static readonly string[] Rows =
    [
        "-----------.11..-----------",
        "----------6.....6----------",
        "----------...d...----------",
        "-22..3---4...=...3---56..4-",
        "2.....3--.........--4.....6",
        "..L......|...=...|......L..",
        ".a=======|===S===|=======c.",
        ".........|...=...|.........",
        "2.....7--4...b...3--7.....5",
        "-28..7----...L...----33..5-",
        "----------85...28----------",
        "-----------..3..-----------",
    ];

    public static readonly int OriginRow = Array.FindIndex(Rows, row => row.Contains('S'));
    public static readonly int OriginColumn = Rows[OriginRow].IndexOf('S');
    private static readonly int West = Rows[OriginRow].IndexOf('|');
    private static readonly int East = Rows[OriginRow].LastIndexOf('|');

    public static int Zone(int column) => column < West ? 0 : column > East ? 2 : 1;
}
