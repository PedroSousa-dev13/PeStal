namespace SymDsp
{
    /// <summary>
    /// How a host should present a parameter. None of it changes the DSP. Backends pass it through (the C++
    /// backend as a descriptor table), so a host wrapper can register parameters without per-effect code.
    /// </summary>
    public class ParamOptions
    {
        public string? Description { get; init; }

        /// <summary>A .NET composite format for the value, for example "{0:0}hz".</summary>
        public string? Format { get; init; }

        /// <summary>The increment for UI controls; null leaves it to the host.</summary>
        public double? Step { get; init; }

        /// <summary>
        /// The control's taper: the value's position in [min, max] is the control position to this power, so
        /// 2 or 3 gives the low end more travel. Negative values mirror the curve toward the high end.
        /// </summary>
        public double Power { get; init; } = 1.0;

        /// <summary>A secondary control that a host may tuck away.</summary>
        public bool Advanced { get; init; }

        /// <summary>Host-specific hints, by convention keyed "host.name", for example "stompbox.bpmSync".</summary>
        public Dictionary<string, string> Meta { get; } = new();
    }

    /// <summary>The effect's name and description for hosts. Without it, the name is the class name.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public class DspEffectInfoAttribute : Attribute
    {
        public string? Name { get; init; }
        public string? Description { get; init; }
        public string? Category { get; init; }
    }

    /// <summary>A host-specific hint for the effect, by convention keyed "host.name".</summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public class DspMetaAttribute(string key, string value) : Attribute
    {
        public string Key { get; } = key;
        public string Value { get; } = value;
    }

    /// <summary>The effect-level metadata of a graph, from the effect's attributes.</summary>
    public class EffectInfo
    {
        public string Name { get; init; } = "Effect";
        public string? Description { get; init; }
        public string? Category { get; init; }
        public IReadOnlyDictionary<string, string> Meta { get; init; } = new Dictionary<string, string>();

        public static EffectInfo FromType(Type effectType)
        {
            var info = (DspEffectInfoAttribute?)Attribute.GetCustomAttribute(effectType, typeof(DspEffectInfoAttribute));
            var meta = new Dictionary<string, string>();

            foreach (DspMetaAttribute m in Attribute.GetCustomAttributes(effectType, typeof(DspMetaAttribute)))
                meta[m.Key] = m.Value;

            return new EffectInfo
            {
                Name = info?.Name ?? effectType.Name,
                Description = info?.Description,
                Category = info?.Category,
                Meta = meta,
            };
        }
    }
}
