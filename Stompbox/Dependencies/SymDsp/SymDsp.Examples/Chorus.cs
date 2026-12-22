using SymDsp.StdLib;

namespace SymDsp.Examples
{
    /// <summary>
    /// A three-voice chorus: copies of the input, each delayed by a slowly swept time, with the sweeps a third
    /// of a cycle apart. All voices read one shared delay buffer.
    /// </summary>
    public class Chorus : DspEffect
    {
        private const int Voices = 3;

        // The longest sweep: 30 ms base delay plus 10 ms depth.
        private const double MaxDelaySeconds = 0.04;

        public override Signal Build(Signal input)
        {
            var rateHz = Param("rate", defaultValue: 0.8, min: 0.05, max: 5.0);
            var delayMs = Param("delayMS", defaultValue: 12.0, min: 1.0, max: 30.0);
            var depthMs = Param("depthMS", defaultValue: 3.0, min: 0.0, max: 10.0);
            var mix = Param("mix", defaultValue: 0.5, min: 0.0, max: 1.0);

            Signal phase = rateHz.Phasor();
            Signal samplesPerMs = 0.001 * SampleRate;

            Signal wet = Enumerable.Range(0, Voices)
                .Select(voice =>
                {
                    Signal lfo = DspMath.Sin(2.0 * Math.PI * (phase + ((double)voice / Voices)));
                    Signal delaySamples = (delayMs + (depthMs * lfo)) * samplesPerMs;

                    return input.LinearDelay(delaySamples, MaxDelaySeconds);
                })
                .Aggregate((a, b) => a + b);

            return input.DryWetMix(wet * (1.0 / Voices), mix);
        }
    }
}
