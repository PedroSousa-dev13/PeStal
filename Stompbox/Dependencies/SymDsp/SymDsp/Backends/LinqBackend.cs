using System.Reflection;

namespace SymDsp
{
    using LinqExpr = System.Linq.Expressions.Expression;
    using LinqParam = System.Linq.Expressions.ParameterExpression;

    public class JitDspInstance
    {
        private readonly Action<float[], float[][], int, double[], Array[]> _processDelegate;
        private readonly Dictionary<string, int> _paramSlots;
        private readonly HashSet<string> _outputParams;
        private readonly double[] _storage;
        private readonly IReadOnlyList<DelayLineSymbol> _delayLines;
        private readonly Type _bufferElementType;
        private readonly Array[] _buffers;

        // Reused by the single-output Process, so it doesn't allocate per call.
        private readonly float[][] _singleOutput = new float[1][];

        internal JitDspInstance(
            Action<float[], float[][], int, double[], Array[]> processDelegate,
            Dictionary<string, int> paramSlots,
            double[] initialStorage,
            IReadOnlyList<DelayLineSymbol> delayLines,
            Type bufferElementType,
            int numOutputs,
            IReadOnlyList<string> outputParameterNames)
        {
            _processDelegate = processDelegate;
            _paramSlots = paramSlots;
            _storage = initialStorage;
            _delayLines = delayLines;
            _bufferElementType = bufferElementType;
            _buffers = new Array[delayLines.Count];

            NumOutputs = numOutputs;
            OutputParameterNames = outputParameterNames;
            _outputParams = outputParameterNames.ToHashSet();

            Prepare(initialStorage[LinqBackend.SampleRateSlot]);
        }

        /// <summary>1, or more for a DspMultiOutputEffect.</summary>
        public int NumOutputs { get; }

        public void Prepare(double sampleRate)
        {
            _storage[LinqBackend.SampleRateSlot] = sampleRate;

            for (int i = 0; i < _delayLines.Count; i++)
                _buffers[i] = Array.CreateInstance(_bufferElementType, _delayLines[i].BufferSize(sampleRate));
        }

        /// <summary>Sets an input parameter. Unknown names and output parameters are ignored.</summary>
        public void SetParameter(string name, double value)
        {
            if (_paramSlots.TryGetValue(name, out int slot) && !_outputParams.Contains(name))
                _storage[slot] = value;
        }

        /// <summary>The output parameters' names, in declaration order.</summary>
        public IReadOnlyList<string> OutputParameterNames { get; }

        /// <summary>Any parameter's value; an output parameter's is from the last sample of the last Process call.</summary>
        public double GetParameter(string name) =>
            _paramSlots.TryGetValue(name, out int slot)
                ? _storage[slot]
                : throw new ArgumentException($"There's no parameter named '{name}'.", nameof(name));

        /// <summary>Processes a single-output effect.</summary>
        public void Process(float[] input, float[] output, int numSamples)
        {
            if (NumOutputs != 1)
                throw new InvalidOperationException($"The effect has {NumOutputs} outputs; pass an array of them.");

            _singleOutput[0] = output;

            _processDelegate(input, _singleOutput, numSamples, _storage, _buffers);
        }

        public void Process(float[] input, float[] output) => Process(input, output, input.Length);

        /// <summary>Processes into NumOutputs arrays, in the order the effect's Build returned them.</summary>
        public void Process(float[] input, float[][] outputs, int numSamples)
        {
            if (outputs.Length != NumOutputs)
                throw new ArgumentException($"The effect has {NumOutputs} outputs, not {outputs.Length}.", nameof(outputs));

            _processDelegate(input, outputs, numSamples, _storage, _buffers);
        }
    }

    /// <summary>
    /// Compiles a lowered program to a delegate with System.Linq.Expressions. Everything that persists
    /// between calls (sample rate, parameters, state) lives in one double[]: slot 0 is the sample rate, then
    /// the parameters, then the states. It's loaded into typed locals at the start of Process and the state
    /// is stored back at the end. Float values round-trip through double exactly, and so does the delay write
    /// index. Delay buffers are arrays of the sample type, one per line, passed in separately.
    /// </summary>
    internal class LinqBackend : ProgramWalker
    {
        public const int SampleRateSlot = 0;

        private readonly Dictionary<Symbol, LinqParam> _locals = new();
        private readonly Dictionary<Symbol, int> _slots = new();
        private readonly LinqTranslator _translator;

        private readonly LinqParam _in = LinqExpr.Parameter(typeof(float[]), "in");
        private readonly LinqParam _out = LinqExpr.Parameter(typeof(float[][]), "out");
        private readonly List<LinqParam> _outputLocals = new();
        private readonly LinqParam _numSamples = LinqExpr.Parameter(typeof(int), "numSamples");
        private readonly LinqParam _storage = LinqExpr.Parameter(typeof(double[]), "storage");
        private readonly LinqParam _buffers = LinqExpr.Parameter(typeof(Array[]), "buffers");
        private readonly LinqParam _i = LinqExpr.Variable(typeof(int), "i");

        private readonly List<LinqExpr> _body = new();
        private readonly List<LinqExpr> _loopBody = new();
        private List<LinqExpr> _current;

        private LinqBackend()
        {
            _translator = new LinqTranslator(this);
            _current = _body;
        }

        public static JitDspInstance Compile(LoweredProgram program)
        {
            var backend = new LinqBackend();

            return backend.CompileProgram(program);
        }

        private JitDspInstance CompileProgram(LoweredProgram program)
        {
            var initialStorage = new List<double> { 48000.0 };
            _slots[program.SampleRate] = SampleRateSlot;

            var paramSlots = new Dictionary<string, int>();

            foreach (var p in program.Parameters)
            {
                _slots[p] = initialStorage.Count;
                paramSlots[p.Decl.Name] = initialStorage.Count;
                initialStorage.Add(p.Decl.DefaultValue);
            }

            foreach (var s in program.States)
            {
                _slots[s] = initialStorage.Count;
                initialStorage.Add(s.Decl.InitialValue);
            }

            // An output parameter's working copy lives in its parameter's slot: loaded at the start of Process,
            // stored at the end.
            foreach (var local in program.OutputParams.Select(u => u.Local))
                _slots[local] = _slots[local.Param];

            _slots[program.WriteIndex] = initialStorage.Count;
            initialStorage.Add(0.0);

            WalkProcess(program);

            var lambda = LinqExpr.Lambda<Action<float[], float[][], int, double[], Array[]>>(
                LinqExpr.Block(_locals.Values.Concat(_outputLocals).Append(_i), _body),
                _in, _out, _numSamples, _storage, _buffers);

            return new JitDspInstance(
                lambda.Compile(),
                paramSlots,
                initialStorage.ToArray(),
                program.DelayLines,
                ClrType(program.SampleType),
                program.Outputs.Count,
                program.Parameters.Where(p => p.Decl.IsOutput).Select(p => p.Decl.Name).ToList());
        }

        protected override void BeginProcess(LoweredProgram program)
        {
            // Each output array into a local, once per call.
            for (int i = 0; i < program.Outputs.Count; i++)
            {
                var local = LinqExpr.Variable(typeof(float[]), $"out{i}");

                _outputLocals.Add(local);
                _current.Add(LinqExpr.Assign(local, LinqExpr.ArrayIndex(_out, LinqExpr.Constant(i))));
            }

            for (int i = 0; i < program.DelayLines.Count; i++)
            {
                var line = program.DelayLines[i];
                var buffer = Local(line);

                _current.Add(LinqExpr.Assign(
                    buffer,
                    LinqExpr.Convert(LinqExpr.ArrayIndex(_buffers, LinqExpr.Constant(i)), buffer.Type)));

                _current.Add(LinqExpr.Assign(
                    Local(line.Mask),
                    LinqExpr.Subtract(LinqExpr.ArrayLength(buffer), LinqExpr.Constant(1))));
            }

            foreach (var symbol in PersistentSymbols(program))
                _current.Add(LinqExpr.Assign(Local(symbol), FromStorage(symbol)));
        }

        /// <summary>The values kept in storage between Process calls.</summary>
        private static IEnumerable<Symbol> PersistentSymbols(LoweredProgram program)
        {
            yield return program.SampleRate;

            foreach (var p in program.Parameters)
                yield return p;

            foreach (var s in program.States)
                yield return s;

            foreach (var o in program.OutputParams)
                yield return o.Local;

            if (program.DelayLines.Count > 0)
                yield return program.WriteIndex;
        }

        protected override void EmitAssign(Assign assign) =>
            _current.Add(LinqExpr.Assign(Local(assign.Target), _translator.Translate(assign.Value)));

        protected override void BeginSampleLoop(LoweredProgram program)
        {
            _current = _loopBody;

            LinqExpr read = LinqExpr.ArrayIndex(_in, _i);
            _current.Add(LinqExpr.Assign(Local(program.Input), ConvertNumber(read, NumType.F32, program.Input.Type)));
        }

        protected override void EmitOutput(int index, LExpr output) =>
            _current.Add(LinqExpr.Assign(
                LinqExpr.ArrayAccess(_outputLocals[index], _i),
                ConvertNumber(_translator.Translate(output), output.Type, NumType.F32)));

        protected override void EmitStore(BufferStore store) =>
            _current.Add(LinqExpr.Assign(
                LinqExpr.ArrayAccess(Local(store.Line), _translator.Translate(store.Index)),
                _translator.Translate(store.Value)));

        protected override void EmitOutputParam(OutputParamUpdate update) =>
            _current.Add(LinqExpr.Assign(Local(update.Local), _translator.Translate(update.Value)));

        protected override void EmitCommit(Commit commit) =>
            _current.Add(LinqExpr.Assign(Local(commit.Target), _translator.Translate(commit.Value)));

        protected override void EndSampleLoop(LoweredProgram program)
        {
            _loopBody.Add(LinqExpr.PostIncrementAssign(_i));

            var breakLabel = LinqExpr.Label("LoopBreak");

            _current = _body;
            _current.Add(LinqExpr.Assign(_i, LinqExpr.Constant(0)));
            _current.Add(LinqExpr.Loop(
                LinqExpr.IfThenElse(
                    LinqExpr.LessThan(_i, _numSamples),
                    LinqExpr.Block(_loopBody),
                    LinqExpr.Break(breakLabel)),
                breakLabel));
        }

        protected override void EndProcess(LoweredProgram program)
        {
            var stored = program.States.Cast<Symbol>().Concat(program.OutputParams.Select(o => o.Local));

            if (program.DelayLines.Count > 0)
                stored = stored.Append(program.WriteIndex);

            foreach (var s in stored)
                _current.Add(LinqExpr.Assign(Slot(s), ConvertNumber(Local(s), s.Type, NumType.F64)));
        }

        private LinqParam Local(Symbol symbol)
        {
            if (!_locals.TryGetValue(symbol, out var local))
            {
                // A delay line's local is its buffer, an array of the element type.
                Type type = symbol is DelayLineSymbol ? ClrType(symbol.Type).MakeArrayType() : ClrType(symbol.Type);

                local = LinqExpr.Variable(type, symbol.Name);
                _locals[symbol] = local;
            }

            return local;
        }

        private LinqExpr Slot(Symbol symbol) => LinqExpr.ArrayAccess(_storage, LinqExpr.Constant(_slots[symbol]));

        private LinqExpr FromStorage(Symbol symbol) => ConvertNumber(Slot(symbol), NumType.F64, symbol.Type);

        private static LinqExpr ConvertNumber(LinqExpr value, NumType from, NumType to) =>
            from == to ? value : LinqExpr.Convert(value, ClrType(to));

        private static Type ClrType(NumType type) => type switch
        {
            NumType.F64 => typeof(double),
            NumType.F32 => typeof(float),
            NumType.Bool => typeof(bool),
            NumType.I32 => typeof(int),
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };

        private class LinqTranslator(LinqBackend backend) : ExprTranslator<LinqExpr>
        {
            protected override LinqExpr Const(double value, NumType type) => type switch
            {
                NumType.F32 => LinqExpr.Constant((float)value),
                NumType.I32 => LinqExpr.Constant((int)value),
                _ => LinqExpr.Constant(value),
            };

            protected override LinqExpr Ref(Symbol symbol) => backend.Local(symbol);

            protected override LinqExpr Unary(UnaryOp op, LinqExpr operand, NumType type) => LinqExpr.Negate(operand);

            protected override LinqExpr Binary(BinaryOp op, LinqExpr left, LinqExpr right, NumType operandType) => op switch
            {
                BinaryOp.Add => LinqExpr.Add(left, right),
                BinaryOp.Sub => LinqExpr.Subtract(left, right),
                BinaryOp.Mul => LinqExpr.Multiply(left, right),
                BinaryOp.Div => LinqExpr.Divide(left, right),
                BinaryOp.Lt => LinqExpr.LessThan(left, right),
                BinaryOp.Le => LinqExpr.LessThanOrEqual(left, right),
                BinaryOp.Gt => LinqExpr.GreaterThan(left, right),
                BinaryOp.Ge => LinqExpr.GreaterThanOrEqual(left, right),
                BinaryOp.BitAnd => LinqExpr.And(left, right),
                BinaryOp.Min or BinaryOp.Max => LinqExpr.Call(MathMethod(op.ToString(), operandType, 2), left, right),
                _ => throw new NotSupportedException($"Unknown operator {op}."),
            };

            protected override LinqExpr Intrinsic(MathFn fn, LinqExpr[] args, NumType type) =>
                LinqExpr.Call(MathMethod(fn.ToString(), type, args.Length), args);

            protected override LinqExpr Select(LinqExpr condition, LinqExpr ifTrue, LinqExpr ifFalse, NumType type) =>
                LinqExpr.Condition(condition, ifTrue, ifFalse);

            protected override LinqExpr Convert(LinqExpr operand, NumType from, NumType to)
            {
                // LINQ has no bool-to-number conversion: false is 0, true is 1.
                if (from == NumType.Bool)
                    return LinqExpr.Condition(operand, Const(1.0, to), Const(0.0, to));

                return LinqExpr.Convert(operand, ClrType(to));
            }

            protected override LinqExpr Load(DelayLineSymbol line, LinqExpr index) =>
                LinqExpr.ArrayIndex(backend.Local(line), index);

            // The values are constant, so the compiled delegate holds the array itself.
            protected override LinqExpr TableLoad(TableSymbol table, LinqExpr index) =>
                LinqExpr.ArrayIndex(LinqExpr.Constant(table.Table.ValuesArray), index);

            // MathF for float, Math for double, so float math stays in float.
            private static MethodInfo MathMethod(string name, NumType type, int argCount)
            {
                Type mathType = type == NumType.F32 ? typeof(MathF) : typeof(Math);
                Type[] argTypes = Enumerable.Repeat(ClrType(type), argCount).ToArray();

                return mathType.GetMethod(name, argTypes)
                    ?? throw new NotSupportedException($"{mathType.Name}.{name} not found.");
            }
        }
    }
}
