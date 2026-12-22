namespace SymDsp
{
    // The lowered program: what every backend translates. All semantic decisions have been made by the time
    // it exists. Every expression has a concrete type, conversions are explicit nodes, block-rate math is
    // hoisted into Block, shared values are temporaries, and Commit only reads values computed beforehand.
    // Backends never decide anything; they only spell it out.

    internal enum NumType
    {
        F64,
        F32,
        Bool,

        /// <summary>32-bit integer, for ring-buffer indices.</summary>
        I32,
    }

    internal abstract class Symbol(NumType type)
    {
        public NumType Type { get; } = type;

        /// <summary>The identifier in generated code, unique across every symbol of the program.</summary>
        public string Name { get; set; } = "";
    }

    internal class InputSymbol(NumType type) : Symbol(type);

    internal class SampleRateSymbol(NumType type) : Symbol(type);

    internal class ParamSymbol(ParamDecl decl, int index, NumType type) : Symbol(type)
    {
        public ParamDecl Decl { get; } = decl;

        /// <summary>Index used by the generated SetParameter(int, double).</summary>
        public int Index { get; } = index;
    }

    internal class StateSymbol(StateDecl decl, NumType type) : Symbol(type)
    {
        public StateDecl Decl { get; } = decl;
    }

    internal class TempSymbol(NumType type) : Symbol(type);

    /// <summary>
    /// An output parameter's working copy, assigned every sample in the sample type and stored into the
    /// parameter (its public member) once Process ends.
    /// </summary>
    internal class OutputLocalSymbol(ParamSymbol param, NumType type) : Symbol(type)
    {
        public ParamSymbol Param { get; } = param;
    }

    /// <summary>A delay line's buffer. Its type is the element type (the sample type).</summary>
    internal class DelayLineSymbol(DelayLine line, NumType type) : Symbol(type)
    {
        public DelayLine Line { get; } = line;

        /// <summary>The buffer length minus one, loaded once per Process call.</summary>
        public DelayMaskSymbol Mask { get; } = new();

        public int BufferSize(double sampleRate) => DelaySizing.BufferSize(Line.MaxSeconds, Line.MaxSamples, sampleRate);
    }

    /// <summary>A constant table. Its values are stored in double; loads convert to the type they need.</summary>
    internal class TableSymbol(DspTable table) : Symbol(NumType.F64)
    {
        public DspTable Table { get; } = table;
    }

    internal class DelayMaskSymbol() : Symbol(NumType.I32);

    /// <summary>The slot every delay line writes this sample (masked per line). Advances by one per sample.</summary>
    internal class WriteIndexSymbol() : Symbol(NumType.I32);

    /// <summary>The sizing rule every backend follows, so a buffer is never too short for its taps.</summary>
    internal static class DelaySizing
    {
        /// <summary>The write index wraps here. Buffer lengths are powers of two up to this, so masking a
        /// wrapped index still gives the right slot.</summary>
        public const int WriteIndexWrapMask = (1 << 30) - 1;

        /// <summary>
        /// The smallest power of two at least two more than the longest delay. A tap of n samples needs n + 1
        /// slots, and one more covers a clamp limit computed in float rounding up past the double value here.
        /// </summary>
        public static int BufferSize(double maxSeconds, double maxSamples, double sampleRate)
        {
            double maxLength = Math.Floor((maxSeconds * sampleRate) + maxSamples);

            if (!(maxLength >= 0.0 && maxLength <= WriteIndexWrapMask / 2))
                throw new ArgumentOutOfRangeException(nameof(sampleRate), $"A delay of {maxLength} samples is too long.");

            int size = 1;

            while (size < (int)maxLength + 2)
                size *= 2;

            return size;
        }
    }

    internal abstract class LExpr(NumType type)
    {
        public NumType Type { get; } = type;

        /// <summary>
        /// Pure expressions give the same result for the same operands, so identical ones are merged.
        /// Every expression is pure today; future impure ones (noise, anything with side effects) override
        /// this to return false, so two of them never become one.
        /// </summary>
        public virtual bool IsPure => true;
    }

    internal class LConst(double value, NumType type) : LExpr(type)
    {
        public double Value { get; } = value;
    }

    internal class LRef(Symbol symbol) : LExpr(symbol.Type)
    {
        public Symbol Symbol { get; } = symbol;
    }

    internal class LUnary(UnaryOp op, LExpr operand) : LExpr(operand.Type)
    {
        public UnaryOp Op { get; } = op;
        public LExpr Operand { get; } = operand;
    }

    /// <summary>Both operands have the same type. Comparisons produce Bool; everything else the operand type.</summary>
    internal class LBinary(BinaryOp op, LExpr left, LExpr right)
        : LExpr(BinaryNode.IsComparison(op) ? NumType.Bool : left.Type)
    {
        public BinaryOp Op { get; } = op;
        public LExpr Left { get; } = left;
        public LExpr Right { get; } = right;
    }

    internal class LIntrinsic(MathFn fn, IReadOnlyList<LExpr> args, NumType type) : LExpr(type)
    {
        public MathFn Fn { get; } = fn;
        public IReadOnlyList<LExpr> Args { get; } = args;
    }

    internal class LSelect(LExpr condition, LExpr ifTrue, LExpr ifFalse) : LExpr(ifTrue.Type)
    {
        public LExpr Condition { get; } = condition;
        public LExpr IfTrue { get; } = ifTrue;
        public LExpr IfFalse { get; } = ifFalse;
    }

    /// <summary>F64 to F32, F32 to F64, or Bool to a number (false is 0, true is 1).</summary>
    internal class LConvert(LExpr operand, NumType type) : LExpr(type)
    {
        public LExpr Operand { get; } = operand;
    }

    /// <summary>One element of a delay line's buffer.</summary>
    internal class LBufferLoad(DelayLineSymbol line, LExpr index) : LExpr(line.Type)
    {
        public DelayLineSymbol Line { get; } = line;
        public LExpr Index { get; } = index;
    }

    /// <summary>One entry of a constant table; the index is an I32 already within the table.</summary>
    internal class LTableLoad(TableSymbol table, LExpr index) : LExpr(table.Type)
    {
        public TableSymbol Table { get; } = table;
        public LExpr Index { get; } = index;
    }

    internal abstract record Statement;

    internal record Assign(TempSymbol Target, LExpr Value) : Statement;

    /// <summary>Writes this sample's value into a delay line, before any tap that might read it.</summary>
    internal record BufferStore(DelayLineSymbol Line, LExpr Index, LExpr Value) : Statement;

    /// <summary>Sets a value that persists to the next sample: a state, or the delay write index.</summary>
    internal record Commit(Symbol Target, LExpr Value);

    /// <summary>Sets an output parameter's working copy to this sample's value.</summary>
    internal record OutputParamUpdate(OutputLocalSymbol Local, LExpr Value);

    internal record LoweredProgram(
        DspPrecision Precision,
        NumType BlockType,
        NumType SampleType,
        InputSymbol Input,
        SampleRateSymbol SampleRate,
        IReadOnlyList<ParamSymbol> Parameters,
        IReadOnlyList<StateSymbol> States,
        IReadOnlyList<DelayLineSymbol> DelayLines,
        WriteIndexSymbol WriteIndex,     // used only when there are delay lines
        IReadOnlyList<Assign> Block,     // once per Process call, before the sample loop
        IReadOnlyList<Statement> Sample, // per sample, in dependency order
        IReadOnlyList<LExpr> Outputs,    // per sample, after Sample and before Commit; one or more
        IReadOnlyList<Commit> Commits,   // per sample, last; reads only values computed before it
        IReadOnlyList<OutputParamUpdate> OutputParams, // per sample, after Outputs and before Commit
        IReadOnlyList<TableSymbol> Tables);  // constant tables the expressions read
}
