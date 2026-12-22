namespace SymDsp
{
    /// <summary>
    /// What every effect has: parameters and the sample rate. Derive from DspEffect (one output) or
    /// DspMultiOutputEffect (several, such as a crossover's bands).
    /// </summary>
    public abstract class DspEffectBase
    {
        protected Signal SampleRate => DspGraph.SampleRate;

        protected Signal Param(
            string name,
            double defaultValue = 0.0,
            double min = 0.0,
            double max = 1.0,
            ParamOptions? options = null) =>
            DspGraph.Current.AddParameter(name, defaultValue, min, max, options);

        /// <summary>
        /// An output parameter: reports a value to the host, such as gain reduction for a meter, a readout or a
        /// state. The generated code keeps the value at each block's last sample.
        /// </summary>
        protected void OutputParam(
            string name,
            Signal value,
            double min = 0.0,
            double max = 1.0,
            ParamOptions? options = null) =>
            DspGraph.Current.AddOutputParameter(name, value, min, max, options);

        internal abstract Signal[] BuildOutputs(Signal input);
    }

    /// <summary>An effect with one input and one output.</summary>
    public abstract class DspEffect : DspEffectBase
    {
        public abstract Signal Build(Signal input);

        internal override Signal[] BuildOutputs(Signal input) => [Build(input)];
    }

    /// <summary>
    /// An effect with one input and several outputs, in the order Build returns them. The generated C++ takes an
    /// array of output pointers (Process(const float*, float* const*, int)), and the JIT an array of arrays.
    /// </summary>
    public abstract class DspMultiOutputEffect : DspEffectBase
    {
        public abstract Signal[] Build(Signal input);

        internal override Signal[] BuildOutputs(Signal input) => Build(input);
    }

    public static class DspCompiler
    {
        /// <summary>Runs the effect's Build and returns its graph, ready to compile with any backend.</summary>
        public static DspGraph Build<TEffect>() where TEffect : DspEffectBase, new()
        {
            var effect = new TEffect();
            var graph = new DspGraph { Info = EffectInfo.FromType(typeof(TEffect)) };

            using (graph.EnterScope())
            {
                var outputs = effect.BuildOutputs(DspGraph.Input);

                if (outputs.Length == 0)
                    throw new InvalidOperationException($"{typeof(TEffect).Name} has no outputs.");

                graph.Outputs = outputs.Select(o => o.Node).ToList();
            }

            return graph;
        }

        /// <summary>
        /// The effect as a C++ header. source, if given, names where the effect is written (such as its .cs file,
        /// relative to its repository) in the header's first comment, so a reader knows what to edit instead.
        /// </summary>
        public static string CompileCpp(DspGraph graph, string className, DspPrecision precision = DspPrecision.Double,
            string? source = null)
        {
            var program = DspLowering.Lower(graph, precision, reservedNames: [className]);

            return CppBackend.Emit(program, className, graph.Info, source);
        }

        public static string CompileCpp<TEffect>(string? className = null, DspPrecision precision = DspPrecision.Double,
            string? source = null)
            where TEffect : DspEffectBase, new() =>
            CompileCpp(Build<TEffect>(), className ?? typeof(TEffect).Name, precision, source);

        /// <summary>The file name generated C++ headers include for the descriptor types.</summary>
        public const string CppSupportHeaderName = CppBackend.SupportHeaderName;

        /// <summary>The support header's contents: the descriptor types. Put it next to the generated headers.</summary>
        public static string CppSupportHeader() => CppBackend.SupportHeader();

        /// <summary>Writes the effect's header, and the support header next to it.</summary>
        public static void EmitCppFile<TEffect>(
            string outputPath,
            string? className = null,
            DspPrecision precision = DspPrecision.Double,
            string? source = null)
            where TEffect : DspEffectBase, new()
        {
            string cppCode = CompileCpp<TEffect>(className, precision, source);

            File.WriteAllText(outputPath, cppCode);

            string supportPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(outputPath))!, CppSupportHeaderName);

            File.WriteAllText(supportPath, CppSupportHeader());
        }

        public static JitDspInstance CompileJit(DspGraph graph, DspPrecision precision = DspPrecision.Double)
        {
            var program = DspLowering.Lower(graph, precision);

            return LinqBackend.Compile(program);
        }

        public static JitDspInstance CompileJit<TEffect>(DspPrecision precision = DspPrecision.Double)
            where TEffect : DspEffectBase, new() =>
            CompileJit(Build<TEffect>(), precision);
    }

}
