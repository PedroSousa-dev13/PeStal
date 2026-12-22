namespace SymDsp
{
    /// <summary>
    /// Walks a lowered program in the one order every backend uses. A backend only implements the hooks:
    ///
    ///   BeginProcess (load stored values) → Block assignments → BeginSampleLoop (read the input) →
    ///   Sample assignments → Outputs → output parameters → Commits → EndSampleLoop →
    ///   EndProcess (store state and output parameters)
    /// </summary>
    internal abstract class ProgramWalker
    {
        protected void WalkProcess(LoweredProgram program)
        {
            BeginProcess(program);

            foreach (var assign in program.Block)
                EmitAssign(assign);

            BeginSampleLoop(program);

            foreach (var statement in program.Sample)
            {
                switch (statement)
                {
                    case Assign assign:
                        EmitAssign(assign);
                        break;
                    case BufferStore store:
                        EmitStore(store);
                        break;
                    default:
                        throw new NotSupportedException($"Unknown statement {statement.GetType().Name}.");
                }
            }

            for (int i = 0; i < program.Outputs.Count; i++)
                EmitOutput(i, program.Outputs[i]);

            foreach (var update in program.OutputParams)
                EmitOutputParam(update);

            foreach (var commit in program.Commits)
                EmitCommit(commit);

            EndSampleLoop(program);
            EndProcess(program);
        }

        protected abstract void BeginProcess(LoweredProgram program);
        protected abstract void EmitAssign(Assign assign);
        protected abstract void EmitStore(BufferStore store);
        protected abstract void BeginSampleLoop(LoweredProgram program);
        /// <summary>Writes output `index` (0 for a single-output effect) for the current sample.</summary>
        protected abstract void EmitOutput(int index, LExpr output);
        /// <summary>Sets an output parameter's working copy for the current sample.</summary>
        protected abstract void EmitOutputParam(OutputParamUpdate update);
        protected abstract void EmitCommit(Commit commit);
        protected abstract void EndSampleLoop(LoweredProgram program);
        protected abstract void EndProcess(LoweredProgram program);
    }

    /// <summary>Translates a lowered expression into a backend's representation, one hook per node kind.</summary>
    internal abstract class ExprTranslator<T>
    {
        public T Translate(LExpr expr) => expr switch
        {
            LConst c => Const(c.Value, c.Type),
            LRef r => Ref(r.Symbol),
            LUnary u => Unary(u.Op, Translate(u.Operand), u.Type),
            LBinary b => Binary(b.Op, Translate(b.Left), Translate(b.Right), b.Left.Type),
            LIntrinsic i => Intrinsic(i.Fn, i.Args.Select(Translate).ToArray(), i.Type),
            LSelect s => Select(Translate(s.Condition), Translate(s.IfTrue), Translate(s.IfFalse), s.Type),
            LConvert c => Convert(Translate(c.Operand), c.Operand.Type, c.Type),
            LBufferLoad l => Load(l.Line, Translate(l.Index)),
            LTableLoad t => TableLoad(t.Table, Translate(t.Index)),
            _ => throw new NotSupportedException($"Unknown expression {expr.GetType().Name}."),
        };

        protected abstract T Const(double value, NumType type);
        protected abstract T Ref(Symbol symbol);
        protected abstract T Unary(UnaryOp op, T operand, NumType type);

        /// <summary>operandType is the type of both operands; comparisons produce Bool.</summary>
        protected abstract T Binary(BinaryOp op, T left, T right, NumType operandType);

        protected abstract T Intrinsic(MathFn fn, T[] args, NumType type);
        protected abstract T Select(T condition, T ifTrue, T ifFalse, NumType type);
        protected abstract T Convert(T operand, NumType from, NumType to);
        protected abstract T Load(DelayLineSymbol line, T index);
        protected abstract T TableLoad(TableSymbol table, T index);
    }
}
