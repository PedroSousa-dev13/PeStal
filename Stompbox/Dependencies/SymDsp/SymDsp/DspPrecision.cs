namespace SymDsp
{
    /// <summary>
    /// The numeric type generated code computes in. Effects don't choose; it's an option when compiling.
    /// Block-rate math (parameter and coefficient calculations, done once per Process call) and per-sample
    /// math can use different types.
    /// </summary>
    public enum DspPrecision
    {
        /// <summary>Everything in double.</summary>
        Double,

        /// <summary>Everything in float.</summary>
        Float,

        /// <summary>
        /// Per-sample math in float, block-rate math in double. Coefficient calculations are where float
        /// usually hurts (for example low-frequency filter poles), and they run once per block.
        /// </summary>
        FloatSampleDoubleBlock,
    }
}
