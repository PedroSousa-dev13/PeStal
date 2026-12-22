using SymDsp.StdLib;

namespace SymDsp.Examples
{
    /// <summary>
    /// Two saturating one-pole lowpasses in series, their cutoff swept by a sine LFO, mixed with the dry input.
    /// </summary>
    public class ModulatedSaturatingFilter : DspEffect
    {
        public override Signal Build(Signal input)
        {
            var baseCutoff = Param("cutoffHz", defaultValue: 1200.0, min: 20.0, max: 18000.0);
            var drive = Param("drive", defaultValue: 2.5, min: 0.1, max: 10.0);
            var lfoRateHz = Param("lfoRate", defaultValue: 1.5, min: 0.05, max: 20.0);
            var lfoDepthHz = Param("lfoDepth", defaultValue: 400.0, min: 0.0, max: 5000.0);
            var mix = Param("mix", defaultValue: 1.0, min: 0.0, max: 1.0);

            Signal phase = lfoRateHz.Feedback((rate, prevPhase) => prevPhase + (rate / SampleRate));
            Signal modCutoff = baseCutoff + DspMath.Sin(2.0 * Math.PI * phase) * lfoDepthHz;

            Signal wet = input
                .SaturatingOnePole(modCutoff, drive)
                .SaturatingOnePole(modCutoff, drive);

            return (input * (1.0 - mix)) + (wet * mix);
        }
    }
}
