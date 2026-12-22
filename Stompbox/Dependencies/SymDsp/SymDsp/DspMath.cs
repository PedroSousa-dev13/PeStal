namespace SymDsp
{
    public static class DspMath
    {
        public static Signal Sin(Signal x) => Intrinsic(MathFn.Sin, x);
        public static Signal Cos(Signal x) => Intrinsic(MathFn.Cos, x);
        public static Signal Tan(Signal x) => Intrinsic(MathFn.Tan, x);
        public static Signal Tanh(Signal x) => Intrinsic(MathFn.Tanh, x);
        public static Signal Exp(Signal x) => Intrinsic(MathFn.Exp, x);
        public static Signal Log(Signal x) => Intrinsic(MathFn.Log, x);
        public static Signal Sqrt(Signal x) => Intrinsic(MathFn.Sqrt, x);
        public static Signal Abs(Signal x) => Intrinsic(MathFn.Abs, x);
        public static Signal Floor(Signal x) => Intrinsic(MathFn.Floor, x);

        public static Signal Min(Signal a, Signal b) => Signal.Binary(BinaryOp.Min, a, b);
        public static Signal Max(Signal a, Signal b) => Signal.Binary(BinaryOp.Max, a, b);

        /// <summary>
        /// condition ? whenTrue : whenFalse. The condition must be a comparison, such as x > 0.5;
        /// a numeric signal throws when the effect is built.
        /// </summary>
        public static Signal Select(Signal condition, Signal whenTrue, Signal whenFalse) =>
            new(new SelectNode(condition.Node, whenTrue.Node, whenFalse.Node));

        private static Signal Intrinsic(MathFn fn, Signal x) => new(new IntrinsicNode(fn, x.Node));
    }
}
