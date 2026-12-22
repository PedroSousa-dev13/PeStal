using System.Globalization;
using System.Text;

namespace SymDsp
{
    /// <summary>
    /// Shared source-code output for C-like languages (C++ now, C# next). It owns everything both languages
    /// spell the same: operators, parentheses, ternaries, literals, assignments, indentation. A language
    /// supplies types, function names, conversions, declarations and the class around Process.
    /// </summary>
    internal abstract class TextBackend : ProgramWalker
    {
        private readonly StringBuilder _out = new();
        private readonly TextTranslator _translator;

        protected TextBackend()
        {
            _translator = new TextTranslator(this);
        }

        protected int Indent { get; set; }

        protected void Line(string text = "")
        {
            if (text.Length == 0)
                _out.AppendLine();
            else
                _out.Append(' ', Indent * 4).AppendLine(text);
        }

        protected string Result() => _out.ToString();

        protected string Expr(LExpr expr) => _translator.Translate(expr);

        // Language hooks.
        protected abstract string TypeName(NumType type);
        protected abstract string FunctionName(MathFn fn, NumType type);
        protected abstract string MinMaxFunction(BinaryOp op, NumType type);
        protected abstract string ConvertExpr(string operand, NumType from, NumType to);
        protected abstract string LocalDeclaration(NumType type, string name, string value);
        protected abstract string InfinityLiteral(NumType type);
        protected abstract string NaNLiteral(NumType type);

        protected override void EmitAssign(Assign assign) =>
            Line(LocalDeclaration(assign.Target.Type, assign.Target.Name, Expr(assign.Value)));

        protected override void EmitStore(BufferStore store) =>
            Line($"{store.Line.Name}[{Expr(store.Index)}] = {Expr(store.Value)};");

        protected override void EmitCommit(Commit commit) => Line($"{commit.Target.Name} = {Expr(commit.Value)};");

        /// <summary>
        /// A literal of the given type, the same on every machine. The current culture must not be used:
        /// with a comma decimal separator, "(x * 0,5)" compiles silently as the comma operator.
        /// </summary>
        protected string Literal(double value, NumType type)
        {
            if (type == NumType.I32)
                return ((int)value).ToString(CultureInfo.InvariantCulture);

            if (double.IsNaN(value))
                return NaNLiteral(type);

            if (double.IsInfinity(value))
                return value > 0 ? InfinityLiteral(type) : $"(-{InfinityLiteral(type)})";

            string text = type == NumType.F32
                ? ((float)value).ToString("G9", CultureInfo.InvariantCulture)
                : value.ToString("G17", CultureInfo.InvariantCulture);

            if (!text.Contains('.') && !text.Contains('E'))
                text += ".0";

            return type == NumType.F32 ? text + "f" : text;
        }

        private class TextTranslator(TextBackend backend) : ExprTranslator<string>
        {
            protected override string Const(double value, NumType type) => backend.Literal(value, type);

            protected override string Ref(Symbol symbol) => symbol.Name;

            // "(- -0.5)", not "(--0.5)", which would be a decrement.
            protected override string Unary(UnaryOp op, string operand, NumType type) =>
                operand.StartsWith('-') ? $"(- {operand})" : $"(-{operand})";

            protected override string Binary(BinaryOp op, string left, string right, NumType operandType) => op switch
            {
                BinaryOp.Add => $"({left} + {right})",
                BinaryOp.Sub => $"({left} - {right})",
                BinaryOp.Mul => $"({left} * {right})",
                BinaryOp.Div => $"({left} / {right})",
                BinaryOp.Lt => $"({left} < {right})",
                BinaryOp.Le => $"({left} <= {right})",
                BinaryOp.Gt => $"({left} > {right})",
                BinaryOp.Ge => $"({left} >= {right})",
                BinaryOp.BitAnd => $"({left} & {right})",
                BinaryOp.Min or BinaryOp.Max => $"{backend.MinMaxFunction(op, operandType)}({left}, {right})",
                _ => throw new NotSupportedException($"Unknown operator {op}."),
            };

            protected override string Intrinsic(MathFn fn, string[] args, NumType type) =>
                $"{backend.FunctionName(fn, type)}({string.Join(", ", args)})";

            protected override string Select(string condition, string ifTrue, string ifFalse, NumType type) =>
                $"({condition} ? {ifTrue} : {ifFalse})";

            protected override string Convert(string operand, NumType from, NumType to) =>
                backend.ConvertExpr(operand, from, to);

            protected override string Load(DelayLineSymbol line, string index) => $"{line.Name}[{index}]";

            protected override string TableLoad(TableSymbol table, string index) => $"{table.Name}[{index}]";
        }
    }
}
