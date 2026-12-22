namespace SymDsp
{
    /// <summary>
    /// Turns a built DspGraph into a LoweredProgram. This is the one place semantic decisions are made, so
    /// every backend computes the same thing:
    ///
    /// 1. Typing: every node gets F64, F32 or Bool from the precision and its rate (block or sample).
    ///    Where types meet, an explicit LConvert is inserted, and a Bool used as a number becomes 0 or 1.
    ///    Identical pure expressions are merged into one, whether the author shared them or built them
    ///    separately. This is purely structural (no algebra), so results don't change.
    /// 2. Hoisting and shared values: block-rate math used by per-sample code moves into Block. A value with
    ///    more than one use becomes a temporary, so it's computed once.
    /// 3. Delays: each tap becomes a buffer load at a masked index, and each line gets one store per sample,
    ///    placed before any tap of length 0 that reads it. The write index advances after every commit.
    /// 4. Commit: every next state value is computed before any state is assigned.
    /// 5. Naming: every symbol gets one collision-free identifier (see Namer).
    /// </summary>
    internal static class DspLowering
    {
        public static LoweredProgram Lower(DspGraph graph, DspPrecision precision, IEnumerable<string>? reservedNames = null)
        {
            var outputs = graph.Outputs
                ?? throw new InvalidOperationException("The graph has no output. Build it with DspCompiler.Build.");

            var (blockType, sampleType) = precision switch
            {
                DspPrecision.Double => (NumType.F64, NumType.F64),
                DspPrecision.Float => (NumType.F32, NumType.F32),
                DspPrecision.FloatSampleDoubleBlock => (NumType.F64, NumType.F32),
                _ => throw new ArgumentOutOfRangeException(nameof(precision)),
            };

            // Parameters and the sample rate are only read by block-rate code (directly or via a conversion),
            // so they're stored in the block type. States are read and written per sample.
            var input = new InputSymbol(sampleType);
            var sampleRate = new SampleRateSymbol(blockType);
            var parameters = graph.Parameters.Select((p, i) => new ParamSymbol(p, i, blockType)).ToList();
            var states = graph.States.Select(s => new StateSymbol(s, sampleType)).ToList();
            var delayLines = graph.DelayLines.Select(l => new DelayLineSymbol(l, sampleType)).ToList();
            var writeIndex = new WriteIndexSymbol();

            var typer = new Typer(blockType, sampleType, input, sampleRate, parameters, states, delayLines, writeIndex);

            var typedOutputs = outputs.Select(o => typer.Coerce(o, sampleType)).ToList();

            var outputLocals = parameters
                .Where(p => p.Decl.IsOutput)
                .Select(p => new OutputLocalSymbol(p, sampleType))
                .ToList();

            var typedOutputParams = outputLocals.Select(l => typer.Coerce(l.Param.Decl.Value!, sampleType)).ToList();

            var typedNexts = states
                .Where(s => s.Decl.Next is not null)
                .Select(s => (State: s, Value: typer.Coerce(s.Decl.Next!, sampleType)))
                .ToList();

            var typedWrites = delayLines.ToDictionary(
                l => l,
                l => (Index: typer.StoreIndex(l), Value: typer.Coerce(l.Line.Source!, sampleType)));

            var hoister = new Hoister(
                [
                    .. typedOutputs,
                    .. typedOutputParams,
                    .. typedNexts.Select(n => n.Value),
                    .. typedWrites.Values.SelectMany(w => new[] { w.Index, w.Value }),
                ],
                typedWrites);

            var loweredOutputs = typedOutputs.Select(hoister.Rewrite).ToList();
            var outputParamUpdates = outputLocals
                .Select((l, i) => new OutputParamUpdate(l, hoister.Rewrite(typedOutputParams[i])))
                .ToList();

            var nexts = typedNexts.Select(n => (n.State, Value: hoister.Rewrite(n.Value))).ToList();

            // Lines that no tap of length 0 has stored yet (feedback lines, mostly) are stored here.
            foreach (var line in delayLines)
                hoister.EnsureStored(line);

            // Generators assign states one after another, so a next value that could read a state goes into
            // a temporary first. These temporaries come after every other per-sample assignment.
            var commits = new List<Commit>();

            foreach (var (state, value) in nexts)
            {
                bool safeToAssignDirectly = value is LConst || (value is LRef r && r.Symbol is not StateSymbol);

                if (safeToAssignDirectly)
                {
                    commits.Add(new Commit(state, value));
                    continue;
                }

                var temp = new TempSymbol(value.Type);
                hoister.Sample.Add(new Assign(temp, value));

                commits.Add(new Commit(state, new LRef(temp)));
            }

            // Last, so every load and store this sample used the same write index.
            if (delayLines.Count > 0)
            {
                var advanced = new LBinary(
                    BinaryOp.BitAnd,
                    new LBinary(BinaryOp.Add, new LRef(writeIndex), new LConst(1, NumType.I32)),
                    new LConst(DelaySizing.WriteIndexWrapMask, NumType.I32));

                commits.Add(new Commit(writeIndex, advanced));
            }

            var program = new LoweredProgram(
                precision,
                blockType,
                sampleType,
                input,
                sampleRate,
                parameters,
                states,
                delayLines,
                writeIndex,
                hoister.Block,
                hoister.Sample,
                loweredOutputs,
                commits,
                outputParamUpdates,
                typer.Tables);

            Namer.AssignNames(program, reservedNames ?? []);

            return program;
        }

        /// <summary>Translates IR nodes into typed expressions.</summary>
        private class Typer(
            NumType blockType,
            NumType sampleType,
            InputSymbol input,
            SampleRateSymbol sampleRate,
            IReadOnlyList<ParamSymbol> parameters,
            IReadOnlyList<StateSymbol> states,
            IReadOnlyList<DelayLineSymbol> delayLines,
            WriteIndexSymbol writeIndex)
        {
            private readonly Dictionary<DspNode, bool> _isSampleRate = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<DspNode, LExpr> _typed = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<LExpr, LExpr> _merged = new(ShallowStructuralComparer.Instance);

            private readonly Dictionary<ParamDecl, ParamSymbol> _params = parameters.ToDictionary(p => p.Decl);
            private readonly Dictionary<StateDecl, StateSymbol> _states = states.ToDictionary(s => s.Decl);
            private readonly Dictionary<DelayLine, DelayLineSymbol> _delayLines = delayLines.ToDictionary(l => l.Line);
            private readonly Dictionary<DspTable, TableSymbol> _tables = new(ReferenceEqualityComparer.Instance);

            /// <summary>The tables read so far, in the order first read.</summary>
            public List<TableSymbol> Tables { get; } = [];

            // Every SampleRateNode types to the sample rate symbol, so tap limits can use this one.
            private readonly SampleRateNode _sampleRateNode = new();

            /// <summary>The slot the line writes this sample: writeIndex &amp; mask.</summary>
            public LExpr StoreIndex(DelayLineSymbol line) =>
                Merge(new LBinary(BinaryOp.BitAnd, Merge(new LRef(writeIndex)), Merge(new LRef(line.Mask))));

            /// <summary>The node as an expression of the given type. Constants take the type directly.</summary>
            public LExpr Coerce(DspNode node, NumType type)
            {
                if (node is ConstNode c)
                {
                    if (type == NumType.Bool)
                        throw new InvalidOperationException("A constant can't be used as a condition.");

                    return Merge(new LConst(c.Value, type));
                }

                return Convert(Typed(node), type);
            }

            private LExpr Convert(LExpr expr, NumType type)
            {
                if (expr.Type == type)
                    return expr;

                if (type == NumType.Bool)
                    throw new InvalidOperationException("Only comparisons can be used as conditions.");

                return Merge(new LConvert(expr, type));
            }

            /// <summary>
            /// Returns the existing identical expression, if there is one. Children are always merged before
            /// their parents, so identical subtrees end up as one object, and later passes share it.
            /// </summary>
            private LExpr Merge(LExpr expr)
            {
                if (_merged.TryGetValue(expr, out var existing))
                    return existing;

                _merged[expr] = expr;

                return expr;
            }

            private NumType NumericType(DspNode node) => IsSampleRate(node) ? sampleType : blockType;

            private bool IsSampleRate(DspNode node)
            {
                if (_isSampleRate.TryGetValue(node, out bool known))
                    return known;

                bool result = node switch
                {
                    InputNode or StateReadNode or DelayReadNode => true,
                    ConstNode or ParamNode or SampleRateNode => false,
                    UnaryNode u => IsSampleRate(u.Operand),
                    BinaryNode b => IsSampleRate(b.Left) | IsSampleRate(b.Right),
                    IntrinsicNode i => i.Args.Aggregate(false, (any, a) => IsSampleRate(a) | any),
                    SelectNode s => IsSampleRate(s.Condition) | IsSampleRate(s.IfTrue) | IsSampleRate(s.IfFalse),
                    TableReadNode t => IsSampleRate(t.Index),
                    LoopOutputNode => throw UndelayedLoopOutput(),
                    _ => throw new NotSupportedException($"Unknown node {node.GetType().Name}."),
                };

                _isSampleRate[node] = result;

                return result;
            }

            private LExpr Typed(DspNode node)
            {
                if (_typed.TryGetValue(node, out var existing))
                    return existing;

                LExpr expr = node switch
                {
                    ConstNode c => new LConst(c.Value, blockType),
                    InputNode => new LRef(input),
                    SampleRateNode => new LRef(sampleRate),
                    ParamNode p => new LRef(_params[p.Decl]),
                    StateReadNode s => new LRef(_states[s.Decl]),
                    UnaryNode u => new LUnary(u.Op, Coerce(u.Operand, NumericType(u))),
                    BinaryNode b => new LBinary(b.Op, Coerce(b.Left, NumericType(b)), Coerce(b.Right, NumericType(b))),
                    IntrinsicNode i => new LIntrinsic(i.Fn, i.Args.Select(a => Coerce(a, NumericType(i))).ToList(), NumericType(i)),
                    SelectNode s => Select(s),
                    DelayReadNode d => DelayRead(d),
                    TableReadNode t => TableRead(t),
                    LoopOutputNode => throw UndelayedLoopOutput(),
                    _ => throw new NotSupportedException($"Unknown node {node.GetType().Name}."),
                };

                expr = Merge(expr);
                _typed[node] = expr;

                return expr;
            }

            private static InvalidOperationException UndelayedLoopOutput() =>
                new("A DelayLoop's output is used without a delay. Inside the loop it can only be delayed " +
                    "(y.Delay(...) or LinearDelay), at least one sample.");

            private LExpr Select(SelectNode s)
            {
                NumType resultType = s.Type == DspType.Bool ? NumType.Bool : NumericType(s);

                return new LSelect(
                    Coerce(s.Condition, NumType.Bool),
                    Coerce(s.IfTrue, resultType),
                    Coerce(s.IfFalse, resultType));
            }

            /// <summary>table[index], the index clamped to the table and truncated, in the read's numeric type.</summary>
            private LExpr TableRead(TableReadNode t)
            {
                if (!_tables.TryGetValue(t.Table, out var table))
                {
                    table = new TableSymbol(t.Table);
                    _tables[t.Table] = table;
                    Tables.Add(table);
                }

                // As for delay lengths: Max(0, Min(index, last)) also sends NaN to 0 in C++.
                DspNode clamped = new BinaryNode(
                    BinaryOp.Max,
                    new ConstNode(0.0),
                    new BinaryNode(BinaryOp.Min, t.Index, new ConstNode(t.Table.Count - 1)));

                LExpr real = Coerce(clamped, NumericType(clamped));

                // Truncation, which is the floor here, since the value is at least 0.
                LExpr index = Merge(new LConvert(real, NumType.I32));
                LExpr load = Merge(new LTableLoad(table, index));

                return Convert(load, NumericType(t));
            }

            /// <summary>buffer[(writeIndex - length) &amp; mask], or the store's own slot for length 0.</summary>
            private LExpr DelayRead(DelayReadNode d)
            {
                var line = _delayLines[d.Line];
                LExpr length = DelayLength(d);

                LExpr index = length is LConst { Value: 0.0 }
                    ? StoreIndex(line)
                    : Merge(new LBinary(
                        BinaryOp.BitAnd,
                        Merge(new LBinary(BinaryOp.Sub, Merge(new LRef(writeIndex)), length)),
                        Merge(new LRef(line.Mask))));

                return new LBufferLoad(line, index);
            }

            /// <summary>The tap's length in whole samples, clamped to [MinSamples, the tap's maximum].</summary>
            private LExpr DelayLength(DelayReadNode d)
            {
                // A constant is within the line's maximum by construction.
                if (d.Length is ConstNode c)
                    return Merge(new LConst(Math.Max(d.MinSamples, Math.Floor(c.Value)), NumType.I32));

                DspNode limit = (d.MaxSeconds, d.MaxSamples) switch
                {
                    (0.0, var samples) => new ConstNode(samples),
                    (var seconds, 0.0) => new BinaryNode(BinaryOp.Mul, new ConstNode(seconds), _sampleRateNode),
                    (var seconds, var samples) => new BinaryNode(
                        BinaryOp.Add,
                        new BinaryNode(BinaryOp.Mul, new ConstNode(seconds), _sampleRateNode),
                        new ConstNode(samples)),
                };

                // Max(min, Min(length, limit)) also sends NaN to the minimum in C++: std::min and std::max
                // return their first argument when the comparison is false.
                DspNode clamped = new BinaryNode(
                    BinaryOp.Max,
                    new ConstNode(d.MinSamples),
                    new BinaryNode(BinaryOp.Min, d.Length, limit));

                LExpr real = Coerce(clamped, NumericType(clamped));

                // Truncation, which is the floor here, since the value is at least MinSamples.
                return Merge(new LConvert(real, NumType.I32));
            }
        }

        /// <summary>Decides which expressions become temporaries, and in which section they're computed.</summary>
        private class Hoister
        {
            private readonly Dictionary<LExpr, int> _uses = new(ReferenceEqualityComparer.Instance);
            private readonly HashSet<LExpr> _usedPerSample = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<LExpr, bool> _isSampleRate = new(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<LExpr, LExpr> _rewritten = new(ReferenceEqualityComparer.Instance);

            private readonly IReadOnlyDictionary<DelayLineSymbol, (LExpr Index, LExpr Value)> _writes;
            private readonly HashSet<DelayLineSymbol> _storeStarted = new();

            public Hoister(IEnumerable<LExpr> roots, IReadOnlyDictionary<DelayLineSymbol, (LExpr Index, LExpr Value)> writes)
            {
                _writes = writes;

                // Roots (the output and next state values) are used by the per-sample code.
                foreach (var root in roots)
                    CountUse(root, perSampleUser: true);
            }

            public List<Assign> Block { get; } = new();
            public List<Statement> Sample { get; } = new();

            /// <summary>
            /// Emits the line's store, unless it has been emitted or is being emitted. The second case is a
            /// feedback loop's own tap, inside the value it writes; that tap reads at least 1 sample back, so
            /// it never reads the slot being written.
            /// </summary>
            public void EnsureStored(DelayLineSymbol line)
            {
                if (!_storeStarted.Add(line))
                    return;

                var (index, value) = _writes[line];

                LExpr loweredValue = Rewrite(value);
                LExpr loweredIndex = Rewrite(index);

                Sample.Add(new BufferStore(line, loweredIndex, loweredValue));
            }

            private void CountUse(LExpr expr, bool perSampleUser)
            {
                if (perSampleUser)
                    _usedPerSample.Add(expr);

                bool firstVisit = !_uses.TryGetValue(expr, out int count);
                _uses[expr] = count + 1;

                if (!firstVisit)
                    return;

                bool sampleRate = IsSampleRate(expr);

                foreach (var child in Children(expr))
                    CountUse(child, sampleRate);
            }

            private bool IsSampleRate(LExpr expr)
            {
                if (_isSampleRate.TryGetValue(expr, out bool known))
                    return known;

                bool result = expr switch
                {
                    LConst => false,
                    LRef r => r.Symbol is InputSymbol or StateSymbol or WriteIndexSymbol,
                    LBufferLoad => true,
                    _ => Children(expr).Aggregate(false, (any, c) => IsSampleRate(c) | any),
                };

                _isSampleRate[expr] = result;

                return result;
            }

            /// <summary>The expression with hoisted and shared parts replaced by references to temporaries.</summary>
            public LExpr Rewrite(LExpr expr)
            {
                if (expr is LConst or LRef)
                    return expr;

                // A tap of length 0 reads this sample's value, so the store goes first. Storing can rewrite
                // this very load (a feedback tap), which is why it comes before the lookup.
                if (expr is LBufferLoad load)
                    EnsureStored(load.Line);

                if (_rewritten.TryGetValue(expr, out var existing))
                    return existing;

                // Children first, so temporaries are assigned in dependency order.
                LExpr rebuilt = expr switch
                {
                    LUnary u => new LUnary(u.Op, Rewrite(u.Operand)),
                    LBinary b => new LBinary(b.Op, Rewrite(b.Left), Rewrite(b.Right)),
                    LIntrinsic i => new LIntrinsic(i.Fn, i.Args.Select(Rewrite).ToList(), i.Type),
                    LSelect s => new LSelect(Rewrite(s.Condition), Rewrite(s.IfTrue), Rewrite(s.IfFalse)),
                    LConvert c => new LConvert(Rewrite(c.Operand), c.Type),
                    LBufferLoad l => new LBufferLoad(l.Line, Rewrite(l.Index)),
                    LTableLoad l => new LTableLoad(l.Table, Rewrite(l.Index)),
                    _ => throw new NotSupportedException($"Unknown expression {expr.GetType().Name}."),
                };

                // Rewriting the children can store a delay line whose value is this very expression (a
                // feedback loop's output contains its own tap). That store rewrote it already, so use it.
                if (_rewritten.TryGetValue(expr, out existing))
                    return existing;

                bool sampleRate = IsSampleRate(expr);
                bool shared = _uses.GetValueOrDefault(expr) > 1;

                // Block-rate math becomes a temporary where per-sample code uses it, so it runs once per block.
                // Block-rate math used once by other block-rate math stays inline in that expression.
                bool makeTemp = sampleRate ? shared : shared || _usedPerSample.Contains(expr);

                LExpr result = rebuilt;

                if (makeTemp)
                {
                    var temp = new TempSymbol(expr.Type);
                    var assign = new Assign(temp, rebuilt);

                    if (sampleRate)
                        Sample.Add(assign);
                    else
                        Block.Add(assign);

                    result = new LRef(temp);
                }

                _rewritten[expr] = result;

                return result;
            }

            private static IEnumerable<LExpr> Children(LExpr expr) => expr switch
            {
                LUnary u => [u.Operand],
                LBinary b => [b.Left, b.Right],
                LIntrinsic i => i.Args,
                LSelect s => [s.Condition, s.IfTrue, s.IfFalse],
                LConvert c => [c.Operand],
                LBufferLoad l => [l.Index],
                LTableLoad l => [l.Index],
                _ => [],
            };
        }
    }
}
