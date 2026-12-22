namespace SymDsp
{
    /// <summary>
    /// A constant table of values, such as a measured or precomputed transfer curve, compiled into the effect
    /// (a static array in C++). Read gives one entry; StdLib's TableLookup interpolates between entries.
    /// </summary>
    public class DspTable
    {
        private readonly double[] _values;

        /// <summary>name is used for the generated array's identifier. The values must be finite.</summary>
        public DspTable(string name, IReadOnlyList<double> values)
        {
            if (values.Count == 0)
                throw new ArgumentException("A table needs at least one value.", nameof(values));

            if (values.Any(v => !double.IsFinite(v)))
                throw new ArgumentException("A table's values must be finite.", nameof(values));

            Name = name;
            _values = values.ToArray();
        }

        public string Name { get; }

        public IReadOnlyList<double> Values => _values;

        public int Count => _values.Length;

        /// <summary>
        /// The entry at index, truncated toward zero and clamped to [0, Count - 1]; NaN reads entry 0.
        /// </summary>
        public Signal Read(Signal index) => new(new TableReadNode(this, index.Node));

        internal double[] ValuesArray => _values;
    }
}
