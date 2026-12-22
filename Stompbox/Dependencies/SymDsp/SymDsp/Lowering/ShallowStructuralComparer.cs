namespace SymDsp
{
    /// <summary>
    /// Equality for merging identical expressions: same node kind, type and operator, and the same child
    /// objects. Children are merged before their parents, so comparing them by reference is enough to make
    /// this a full structural comparison. Constants compare by exact bit pattern, so 0.0 and -0.0 stay apart.
    /// Impure expressions are only ever equal to themselves.
    /// </summary>
    internal class ShallowStructuralComparer : IEqualityComparer<LExpr>
    {
        public static readonly ShallowStructuralComparer Instance = new();

        public bool Equals(LExpr? x, LExpr? y)
        {
            if (ReferenceEquals(x, y))
                return true;

            if (x is null || y is null || x.GetType() != y.GetType() || x.Type != y.Type)
                return false;

            if (!x.IsPure || !y.IsPure)
                return false;

            return (x, y) switch
            {
                (LConst a, LConst b) => BitConverter.DoubleToInt64Bits(a.Value) == BitConverter.DoubleToInt64Bits(b.Value),
                (LRef a, LRef b) => ReferenceEquals(a.Symbol, b.Symbol),
                (LUnary a, LUnary b) => a.Op == b.Op && Same(a.Operand, b.Operand),
                (LBinary a, LBinary b) => a.Op == b.Op && Same(a.Left, b.Left) && Same(a.Right, b.Right),
                (LIntrinsic a, LIntrinsic b) => a.Fn == b.Fn && a.Args.Count == b.Args.Count && a.Args.Zip(b.Args).All(p => Same(p.First, p.Second)),
                (LSelect a, LSelect b) => Same(a.Condition, b.Condition) && Same(a.IfTrue, b.IfTrue) && Same(a.IfFalse, b.IfFalse),
                (LConvert a, LConvert b) => Same(a.Operand, b.Operand),
                (LBufferLoad a, LBufferLoad b) => ReferenceEquals(a.Line, b.Line) && Same(a.Index, b.Index),
                (LTableLoad a, LTableLoad b) => ReferenceEquals(a.Table, b.Table) && Same(a.Index, b.Index),
                _ => false,
            };
        }

        public int GetHashCode(LExpr expr)
        {
            if (!expr.IsPure)
                return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(expr);

            var hash = new HashCode();
            hash.Add(expr.GetType());
            hash.Add(expr.Type);

            switch (expr)
            {
                case LConst c:
                    hash.Add(BitConverter.DoubleToInt64Bits(c.Value));
                    break;
                case LRef r:
                    hash.Add(Id(r.Symbol));
                    break;
                case LUnary u:
                    hash.Add(u.Op);
                    hash.Add(Id(u.Operand));
                    break;
                case LBinary b:
                    hash.Add(b.Op);
                    hash.Add(Id(b.Left));
                    hash.Add(Id(b.Right));
                    break;
                case LIntrinsic i:
                    hash.Add(i.Fn);

                    foreach (var arg in i.Args)
                        hash.Add(Id(arg));

                    break;
                case LSelect s:
                    hash.Add(Id(s.Condition));
                    hash.Add(Id(s.IfTrue));
                    hash.Add(Id(s.IfFalse));
                    break;
                case LConvert c:
                    hash.Add(Id(c.Operand));
                    break;
                case LBufferLoad l:
                    hash.Add(Id(l.Line));
                    hash.Add(Id(l.Index));
                    break;
                case LTableLoad l:
                    hash.Add(Id(l.Table));
                    hash.Add(Id(l.Index));
                    break;
            }

            return hash.ToHashCode();
        }

        private static bool Same(LExpr a, LExpr b) => ReferenceEquals(a, b);

        private static int Id(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
    }
}
