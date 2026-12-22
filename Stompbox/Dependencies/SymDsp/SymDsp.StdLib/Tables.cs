namespace SymDsp.StdLib;

public static class Tables
{
    /// <summary>
    /// The table at a fractional position, interpolating linearly between the two nearest entries. The
    /// position is clamped to [0, Count - 1], so beyond the ends the end values hold.
    /// </summary>
    public static Signal TableLookup(this DspTable table, Signal position)
    {
        Signal clamped = DspMath.Max(0.0, DspMath.Min(position, table.Count - 1));
        Signal whole = DspMath.Floor(clamped);
        Signal fraction = clamped - whole;

        Signal earlier = table.Read(whole);
        Signal later = table.Read(whole + 1.0);

        return earlier + ((later - earlier) * fraction);
    }
}
