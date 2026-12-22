using System.Text;

namespace SymDsp
{
    /// <summary>
    /// Gives every symbol of a program one identifier, unique across parameters, states, temporaries, the
    /// fixed names generated code uses, and C++ and C# keywords. Parameters are named first, since they're
    /// part of the generated class's API. A parameter named "fb_0" can no longer collide with a state.
    /// </summary>
    internal static class Namer
    {
        // Identifiers the backends write themselves.
        private static readonly string[] FixedNames =
        [
            "in", "out", "i", "numSamples", "index", "value", "newSampleRate", "state", "storage",
            "Process", "Prepare", "SetParameter", "NumParameters", "State",
            "Reset", "NumOutputs", "GetParameter", "GetEffectInfo", "GetParameterInfo",
            "buffers", "delays", "Delays", "DelayBufferSize",
        ];

        private static readonly string[] Keywords =
        [
            // C++
            "alignas", "alignof", "and", "and_eq", "asm", "auto", "bitand", "bitor", "bool", "break", "case",
            "catch", "char", "char8_t", "char16_t", "char32_t", "class", "compl", "concept", "const", "consteval",
            "constexpr", "constinit", "const_cast", "continue", "co_await", "co_return", "co_yield", "decltype",
            "default", "delete", "do", "double", "dynamic_cast", "else", "enum", "explicit", "export", "extern",
            "false", "float", "for", "friend", "goto", "if", "inline", "int", "long", "mutable", "namespace",
            "new", "noexcept", "not", "not_eq", "nullptr", "operator", "or", "or_eq", "private", "protected",
            "public", "register", "reinterpret_cast", "requires", "return", "short", "signed", "sizeof", "static",
            "static_assert", "static_cast", "struct", "switch", "template", "this", "thread_local", "throw",
            "true", "try", "typedef", "typeid", "typename", "union", "unsigned", "using", "virtual", "void",
            "volatile", "wchar_t", "while", "xor", "xor_eq", "std",

            // C# (those not already listed)
            "abstract", "as", "base", "byte", "checked", "decimal", "event", "finally", "fixed", "foreach",
            "implicit", "interface", "internal", "is", "lock", "null", "object", "override", "params",
            "readonly", "ref", "sbyte", "sealed", "stackalloc", "string", "typeof", "uint", "ulong", "unchecked",
            "unsafe", "ushort", "Math", "MathF",
        ];

        public static void AssignNames(LoweredProgram program, IEnumerable<string> reservedNames)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            used.UnionWith(Keywords);
            used.UnionWith(FixedNames);
            used.UnionWith(reservedNames);

            string Take(string wanted)
            {
                string baseName = Sanitize(wanted);
                string name = baseName;

                for (int n = 2; !used.Add(name); n++)
                    name = $"{baseName}_{n}";

                return name;
            }

            program.SampleRate.Name = Take("sampleRate");
            program.Input.Name = Take("inSample");

            foreach (var p in program.Parameters)
                p.Name = Take(p.Decl.Name);

            foreach (var o in program.OutputParams)
                o.Local.Name = Take($"{o.Local.Param.Name}_value");

            foreach (var s in program.States)
                s.Name = Take($"{s.Decl.Hint}_{s.Decl.Index}");

            foreach (var line in program.DelayLines)
            {
                line.Name = Take($"{line.Line.Hint}_{line.Line.Index}");
                line.Mask.Name = Take($"{line.Name}_mask");
            }

            if (program.DelayLines.Count > 0)
                program.WriteIndex.Name = Take("writeIndex");

            foreach (var table in program.Tables)
                table.Name = Take($"{table.Table.Name}Table");

            int tempIndex = 0;

            foreach (var a in program.Block.Concat(program.Sample.OfType<Assign>()))
                a.Target.Name = Take($"t{tempIndex++}");
        }

        /// <summary>
        /// A valid identifier in both C++ and C#: letters, digits and underscores, not starting with a digit,
        /// and not starting with "__" or "_" plus an uppercase letter (reserved in C++).
        /// </summary>
        private static string Sanitize(string name)
        {
            var sb = new StringBuilder(name.Length);

            foreach (char c in name)
                sb.Append(char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_');

            string result = sb.ToString();

            bool needsPrefix = result.Length == 0
                || char.IsAsciiDigit(result[0])
                || result.StartsWith("__", StringComparison.Ordinal)
                || (result.Length > 1 && result[0] == '_' && char.IsAsciiLetterUpper(result[1]));

            return needsPrefix ? "p" + result : result;
        }
    }
}
