namespace SymDsp
{
    public readonly struct Signal
    {
        internal DspNode Node { get; }

        internal Signal(DspNode node) => Node = node;

        public static implicit operator Signal(double value) => new(new ConstNode(value));

        public static Signal operator +(Signal a, Signal b) => Binary(BinaryOp.Add, a, b);
        public static Signal operator -(Signal a, Signal b) => Binary(BinaryOp.Sub, a, b);
        public static Signal operator *(Signal a, Signal b) => Binary(BinaryOp.Mul, a, b);
        public static Signal operator /(Signal a, Signal b) => Binary(BinaryOp.Div, a, b);
        public static Signal operator -(Signal a) => new(new UnaryNode(UnaryOp.Neg, a.Node));
        public static Signal operator +(Signal a) => a;

        // Comparisons produce a Bool signal: 0 or 1 when used as a number, and the only kind of
        // condition DspMath.Select accepts.
        public static Signal operator >(Signal a, Signal b) => Binary(BinaryOp.Gt, a, b);
        public static Signal operator <(Signal a, Signal b) => Binary(BinaryOp.Lt, a, b);
        public static Signal operator >=(Signal a, Signal b) => Binary(BinaryOp.Ge, a, b);
        public static Signal operator <=(Signal a, Signal b) => Binary(BinaryOp.Le, a, b);

        internal static Signal Binary(BinaryOp op, Signal a, Signal b) => new(new BinaryNode(op, a.Node, b.Node));

        public Signal Prev(double initialValue = 0.0)
        {
            var state = DspGraph.Current.CreateState("z1", initialValue);
            state.Write(this);

            return state.Read();
        }

        public Signal Feedback(Func<Signal, Signal, Signal> loopBody, double initialValue = 0.0)
        {
            var state = DspGraph.Current.CreateState("fb", initialValue);
            Signal next = loopBody(this, state.Read());
            state.Write(next);

            return next;
        }

        /// <summary>
        /// The signal delayed by a number of samples, which can be any signal: a constant, parameter math, or
        /// modulated per sample. 0 is the current sample, and fractional lengths are truncated (StdLib's
        /// LinearDelay interpolates). The length is clamped to [0, maxSeconds × sample rate]. maxSeconds can be
        /// left out when the length is a constant. All delays of the same signal share one buffer.
        /// </summary>
        public Signal Delay(Signal samples, double? maxSeconds = null) =>
            DspGraph.Current.DelayLineFor(Node).Read(samples, minSamples: Node is LoopOutputNode ? 1 : 0, maxSeconds);

        /// <summary>
        /// The signal delayed by a time in seconds. maxSeconds can be left out when the time is a constant,
        /// and a constant time longer than maxSeconds is an error.
        /// </summary>
        public Signal DelaySeconds(Signal seconds, double? maxSeconds = null)
        {
            if (seconds.Node is ConstNode c)
            {
                if (maxSeconds is double max && c.Value > max)
                {
                    throw new ArgumentException(
                        $"The delay of {c.Value} s is longer than maxSeconds ({max} s).", nameof(seconds));
                }

                maxSeconds ??= c.Value;
            }

            return Delay(seconds * DspGraph.SampleRate, maxSeconds);
        }

        /// <summary>
        /// Feedback through a delay line whose taps the loop chooses, as in a flanger, chorus or modulated
        /// echo. loopBody gets the input and the loop's output y, and returns the loop's output, which is
        /// written to the loop's line. y can only be delayed: every y.Delay(...) (and so StdLib's LinearDelay)
        /// reads the line, at least 1 sample back, so the taps can be fractional and change every sample. Using
        /// y undelayed would be a loop with no delay, and compiling refuses it.
        /// </summary>
        public Signal DelayLoop(Func<Signal, Signal, Signal> loopBody)
        {
            var graph = DspGraph.Current;
            var line = graph.CreateDelayLine("loop");
            var loopOutput = new LoopOutputNode(line);

            graph.ShareDelayLine(loopOutput, line);

            Signal next = loopBody(this, new Signal(loopOutput));

            line.Source = next.Node;

            // Delays of the loop's output outside the loop read the same buffer.
            graph.ShareDelayLine(next.Node, line);

            return next;
        }

        /// <summary>
        /// Feedback through a delay line, as in an echo or comb filter. loopBody gets the input and the loop's
        /// output from `samples` ago (at least 1 sample), and returns the loop's output, which is written to
        /// the line. maxSeconds can be left out when the length is a constant. DelayLoop is the general form,
        /// for taps that are fractional or several.
        /// </summary>
        public Signal DelayFeedback(Signal samples, Func<Signal, Signal, Signal> loopBody, double? maxSeconds = null)
        {
            var graph = DspGraph.Current;
            var line = graph.CreateDelayLine("fbdl");

            Signal delayed = line.Read(samples, minSamples: 1, maxSeconds);
            Signal next = loopBody(this, delayed);

            line.Source = next.Node;

            // Delays of the loop's output can read the same buffer.
            graph.ShareDelayLine(next.Node, line);

            return next;
        }
    }

    /// <summary>
    /// A ring buffer holding the recent values of one signal. Every tap of that signal reads the same line,
    /// and it's sized at Prepare for the longest tap.
    /// </summary>
    internal class DelayLine(string hint, int index)
    {
        /// <summary>Short name used for generated identifiers, for example "dl" or "fbdl".</summary>
        public string Hint { get; } = hint;

        /// <summary>Position in the graph's delay line list.</summary>
        public int Index { get; } = index;

        /// <summary>The value written each sample. Set when the line is created, or when a feedback loop
        /// has been built.</summary>
        public DspNode? Source { get; set; }

        /// <summary>The largest maximum of any tap: the buffer holds MaxSeconds × sample rate + MaxSamples.</summary>
        public double MaxSeconds { get; private set; }

        public double MaxSamples { get; private set; }

        public Signal Read(Signal samples, int minSamples, double? maxSeconds)
        {
            if (maxSeconds is double max && !(max >= 0.0 && double.IsFinite(max)))
                throw new ArgumentOutOfRangeException(nameof(maxSeconds), "maxSeconds must be zero or more.");

            double tapSeconds;
            double tapSamples;

            if (samples.Node is ConstNode c)
            {
                if (!double.IsFinite(c.Value))
                    throw new ArgumentOutOfRangeException(nameof(samples), "A delay length must be finite.");

                tapSeconds = maxSeconds ?? 0.0;
                tapSamples = Math.Max(minSamples, Math.Floor(c.Value));
            }
            else
            {
                tapSeconds = maxSeconds ?? throw new ArgumentException(
                    "A delay length that isn't a constant needs maxSeconds.", nameof(maxSeconds));
                tapSamples = 0.0;
            }

            MaxSeconds = Math.Max(MaxSeconds, tapSeconds);
            MaxSamples = Math.Max(MaxSamples, tapSamples);

            return new Signal(new DelayReadNode(this, samples.Node, minSamples, tapSeconds, tapSamples));
        }
    }

    /// <summary>A value kept from one sample to the next. Reads see the previous sample's value.</summary>
    public class StateDecl
    {
        internal StateDecl(string hint, int index, double initialValue)
        {
            Hint = hint;
            Index = index;
            InitialValue = initialValue;

            ReadNode = new StateReadNode(this);
        }

        /// <summary>Short name used for generated identifiers, for example "z1" or "bq1".</summary>
        public string Hint { get; }

        /// <summary>Position in the graph's state list.</summary>
        public int Index { get; }

        public double InitialValue { get; }

        internal StateReadNode ReadNode { get; }

        /// <summary>The value the state takes at the end of the sample, or null if it's never written.</summary>
        internal DspNode? Next { get; private set; }

        public Signal Read() => new(ReadNode);

        public void Write(Signal next) => Next = next.Node;
    }

    public class ParamDecl
    {
        internal ParamDecl(
            string name,
            double defaultValue,
            double min,
            double max,
            ParamOptions? options,
            DspNode? value = null)
        {
            Name = name;
            DefaultValue = defaultValue;
            Min = min;
            Max = max;
            Options = options ?? new ParamOptions();
            Value = value;

            Node = new ParamNode(this);
        }

        public string Name { get; }
        public double DefaultValue { get; }
        public double Min { get; }
        public double Max { get; }

        /// <summary>How hosts should present the parameter.</summary>
        public ParamOptions Options { get; }

        /// <summary>
        /// An output parameter: a value the effect reports to the host (a meter, a readout, a state) rather than
        /// one the host sets. Its DefaultValue is its Min, the value before the first Process.
        /// </summary>
        public bool IsOutput => Value is not null;

        /// <summary>An output parameter's value, computed every sample.</summary>
        internal DspNode? Value { get; }

        internal ParamNode Node { get; }
    }

    public class DspGraph
    {
        private readonly List<StateDecl> _states = new();
        private readonly List<ParamDecl> _params = new();
        private readonly Dictionary<string, ParamDecl> _paramsByName = new();
        private readonly List<DelayLine> _delayLines = new();
        private readonly Dictionary<DspNode, DelayLine> _delayLinesBySource = new(ReferenceEqualityComparer.Instance);

        private static readonly AsyncLocal<DspGraph?> _current = new();

        public static DspGraph Current =>
            _current.Value ?? throw new InvalidOperationException(
                "No active DspGraph. Wrap your DSP construction in 'using (graph.EnterScope())'.");

        public static Signal SampleRate => Current.SampleRateSignal;
        public static Signal Input => Current.InputSignal;

        public IReadOnlyList<StateDecl> States => _states;

        /// <summary>
        /// Parameters, input and output, in the order they were declared. Generated code indexes them in this order.
        /// </summary>
        public IReadOnlyList<ParamDecl> Parameters => _params;

        internal InputNode InputNode { get; } = new();
        internal SampleRateNode SampleRateNode { get; } = new();

        /// <summary>The effect's name, description and host hints.</summary>
        public EffectInfo Info { get; set; } = new();

        /// <summary>The effect's outputs (one or more), set when the graph is built.</summary>
        internal IReadOnlyList<DspNode>? Outputs { get; set; }

        /// <summary>How many outputs the effect has: 1, or more for a DspMultiOutputEffect.</summary>
        public int NumOutputs => Outputs?.Count ?? 0;

        public Signal InputSignal => new(InputNode);
        public Signal SampleRateSignal => new(SampleRateNode);

        public IDisposable EnterScope()
        {
            var previous = _current.Value;
            _current.Value = this;

            return new ScopeRestorer(previous);
        }

        private class ScopeRestorer(DspGraph? previous) : IDisposable
        {
            public void Dispose() => _current.Value = previous;
        }

        /// <summary>
        /// Declares a parameter, or returns the one already declared with this name (its range and options
        /// stay as first declared).
        /// </summary>
        public Signal AddParameter(
            string name,
            double defaultValue = 0.0,
            double min = 0.0,
            double max = 1.0,
            ParamOptions? options = null)
        {
            if (_paramsByName.TryGetValue(name, out var decl) && decl.IsOutput)
                throw new ArgumentException($"There's already an output parameter named '{name}'.", nameof(name));

            if (decl is null)
            {
                decl = new ParamDecl(name, defaultValue, min, max, options);

                _params.Add(decl);
                _paramsByName[name] = decl;
            }

            return new Signal(decl.Node);
        }

        /// <summary>
        /// Declares an output parameter: a value the host reads after each Process call, the value at the block's
        /// last sample (see ParamDecl.IsOutput).
        /// </summary>
        public void AddOutputParameter(
            string name,
            Signal value,
            double min = 0.0,
            double max = 1.0,
            ParamOptions? options = null)
        {
            if (_paramsByName.ContainsKey(name))
                throw new ArgumentException($"There's already a parameter named '{name}'.", nameof(name));

            var decl = new ParamDecl(name, min, min, max, options, value.Node);

            _params.Add(decl);
            _paramsByName[name] = decl;
        }

        public StateDecl CreateState(string hint = "state", double initialValue = 0.0)
        {
            var state = new StateDecl(hint, _states.Count, initialValue);
            _states.Add(state);

            return state;
        }

        internal IReadOnlyList<DelayLine> DelayLines => _delayLines;

        /// <summary>The line holding this signal's recent values, created on its first delay.</summary>
        internal DelayLine DelayLineFor(DspNode source)
        {
            if (_delayLinesBySource.TryGetValue(source, out var line))
                return line;

            line = CreateDelayLine("dl");
            line.Source = source;

            _delayLinesBySource[source] = line;

            return line;
        }

        internal DelayLine CreateDelayLine(string hint)
        {
            var line = new DelayLine(hint, _delayLines.Count);
            _delayLines.Add(line);

            return line;
        }

        /// <summary>Lets later delays of the signal read an existing line, unless the signal already has one.</summary>
        internal void ShareDelayLine(DspNode source, DelayLine line) => _delayLinesBySource.TryAdd(source, line);
    }
}
